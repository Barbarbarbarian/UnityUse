/** Numbers the way the C# engine prints them.
 *
 * The C# engine formats with .NET, and .NET does not print like JavaScript:
 *
 *   value        JavaScript      .NET
 *   1e16         "10000000000000000"  "10000000000000000"
 *   1e17         "1e+17"        "1E+17"
 *   1e-5         "0.00001"      "1E-05"
 *   -0           "0"            "-0"
 *   2.675.toFixed(2)  "2.67"    "2.68"   (custom formats round to 15 digits first)
 *
 * A single is shorter still (9 significant digits at most) and turns to scientific
 * notation earlier. All of this was read off the runtime the C# engine bundles
 * (10.0.x); keep it byte-exact. */

/** The digits of a value: `negative`, the significant `digits` without leading or
 * trailing zeros, and `exponent` such that the magnitude is 0.d1d2… × 10^(exponent+1)
 * — equivalently d1.d2… × 10^exponent. Zero has no digits. */
interface DecimalDigits {
  readonly negative: boolean
  readonly digits: string
  readonly exponent: number
}

/** double.ToString() — the default "G": shortest digits that round-trip. */
export function formatDouble(value: number): string {
  return layout(decomposeShortest(value, false), 17)
}

/** float.ToString(): shortest digits that round-trip to the same single. */
export function formatSingle(value: number): string {
  return layout(decomposeShortest(value, true), 9)
}

/** Utf8JsonWriter.WriteNumber(double): the same digits. An integer-valued double
 * is written without a point, which the layout below already gives. */
export const formatJsonNumber = formatDouble

/** Math.Round(double): to the nearest integer, halfway to even. */
export function roundBankers(value: number): number {
  const floor = Math.floor(value)
  const difference = value - floor
  if (difference < 0.5) return floor
  if (difference > 0.5) return floor + 1
  return floor % 2 === 0 ? floor : floor + 1
}

function decomposeShortest(value: number, single: boolean): DecimalDigits {
  if (!Number.isFinite(value)) throw new RangeError(`no .NET text for ${value}`)
  const shortest = single ? shortestSingle(value) : String(value)
  return { ...split(shortest), negative: isNegative(value) }
}

/** The shortest digit string that still parses back to the same single. */
function shortestSingle(value: number): string {
  const exact = Math.fround(value)
  for (let precision = 1; precision < 9; precision++) {
    const candidate = exact.toPrecision(precision)
    if (Math.fround(Number(candidate)) === exact) return candidate
  }
  return exact.toPrecision(9)
}

function isNegative(value: number): boolean {
  return value < 0 || Object.is(value, -0)
}

/** Digits and exponent of a JavaScript number literal ("123.45", "0.001", "1.5e+21"). */
function split(literal: string): Omit<DecimalDigits, 'negative'> {
  const text = literal.startsWith('-') ? literal.slice(1) : literal
  const e = text.indexOf('e')
  const mantissa = e < 0 ? text : text.slice(0, e)
  const power = e < 0 ? 0 : Number(text.slice(e + 1))
  const point = mantissa.indexOf('.')
  const at = point < 0 ? mantissa.length : point
  const all = mantissa.replace('.', '')
  const first = all.search(/[1-9]/)
  if (first < 0) return { digits: '', exponent: 0 }
  return { digits: all.slice(first).replace(/0+$/, ''), exponent: at - first - 1 + power }
}

/** Fixed-point while the integer part fits in `integerDigits`, scientific outside. */
function layout({ negative, digits, exponent }: DecimalDigits, integerDigits: number): string {
  if (digits === '') return negative ? '-0' : '0'
  const sign = negative ? '-' : ''
  if (exponent >= integerDigits || exponent < -4) {
    const mantissa = digits.length === 1 ? digits : `${digits[0]!}.${digits.slice(1)}`
    return `${sign}${mantissa}E${exponent < 0 ? '-' : '+'}${String(Math.abs(exponent)).padStart(2, '0')}`
  }
  if (exponent >= 0) {
    const whole = digits.length > exponent + 1 ? digits.slice(0, exponent + 1) : digits.padEnd(exponent + 1, '0')
    const rest = digits.slice(exponent + 1)
    return `${sign}${whole}${rest === '' ? '' : `.${rest}`}`
  }
  return `${sign}0.${'0'.repeat(-exponent - 1)}${digits}`
}

// ── fixed-point formats ────────────────────────────────────────────────────────

/** "F0", "F1", …: exactly `decimals` decimals, trailing zeros included, never
 * scientific. Rounds the exact binary value, halfway to even — unlike the custom
 * formats, which round a 15-digit value away from zero (see {@link formatCustom}). */
export function formatFixed(value: number, decimals: number): string {
  if (!Number.isFinite(value)) return nonFinite(value)
  const digits = String(scaledHalfEven(value, decimals)).padStart(decimals + 1, '0')
  const sign = isNegative(value) ? '-' : ''
  return decimals === 0 ? `${sign}${digits}` : `${sign}${digits.slice(0, -decimals)}.${digits.slice(-decimals)}`
}

/** round(|value| × 10^decimals), halfway to even, on the exact binary value. */
function scaledHalfEven(value: number, decimals: number): bigint {
  bits.setFloat64(0, Math.abs(value))
  const word = bits.getBigUint64(0)
  const biased = Number((word >> 52n) & 0x7ffn)
  const fraction = word & 0xfffffffffffffn
  // |value| = mantissa × 2^power; subnormals have no implicit leading bit
  const mantissa = biased === 0 ? fraction : fraction | (1n << 52n)
  const power = biased === 0 ? -1074 : biased - 1075
  if (power >= 0) return (mantissa << BigInt(power)) * 10n ** BigInt(decimals)
  const divisor = 1n << BigInt(-power)
  const numerator = mantissa * 10n ** BigInt(decimals)
  const quotient = numerator / divisor
  const twice = (numerator % divisor) << 1n
  return twice > divisor || (twice === divisor && quotient % 2n === 1n) ? quotient + 1n : quotient
}

const bits = new DataView(new ArrayBuffer(8))

function nonFinite(value: number): string {
  return value !== value ? 'NaN' : value > 0 ? '∞' : '-∞'
}

/** "0.#", "0.0##": between `min` and `max` decimals — rounded to at most `max`,
 * trailing zeros dropped down to `min`. */
export function formatCustom(value: number, min: number, max: number, single = false): string {
  if (!Number.isFinite(value)) return nonFinite(value)
  // .NET rounds a floating-point value to 15 significant digits (7 for a single)
  // before a custom format applies to it
  const { negative } = decomposeShortest(value, single)
  let { digits, exponent } = split(value.toPrecision(single ? 7 : 15))

  // Keep the digits down to the `max`-th decimal; everything after decides the rounding
  let keep = exponent + 1 + max
  if (keep < 0) {
    digits = '0'.repeat(-keep) + digits
    exponent += keep
    keep = 0
  }
  if (keep < digits.length) {
    if (digits[keep]! >= '5') {
      // Halfway rounds away from zero — of the 15-digit value, which is what .NET rounds
      const bumped = increment(digits.slice(0, keep))
      // A carry past the kept digits moves the point: 9.99 at one decimal is 10.0
      const grown = bumped.length - keep
      digits = grown > 0 ? bumped.slice(0, grown) : bumped
      exponent += grown
    } else {
      digits = digits.slice(0, keep)
    }
  }

  const whole = exponent >= 0 ? (digits.length > exponent + 1 ? digits.slice(0, exponent + 1) : digits.padEnd(exponent + 1, '0')) : '0'
  const fraction = (exponent >= 0 ? digits.slice(exponent + 1) : `${'0'.repeat(-exponent - 1)}${digits}`)
    .padEnd(max, '0')
    .replace(/0+$/, '')
    .padEnd(min, '0')
  return `${negative ? '-' : ''}${whole}${fraction === '' ? '' : `.${fraction}`}`
}

/** One more, as a decimal digit string ("99" → "100", "" → "1"). */
function increment(digits: string): string {
  const chars = [...(digits === '' ? '0' : digits)]
  for (let i = chars.length - 1; i >= 0; i--) {
    if (chars[i] !== '9') {
      chars[i] = String(Number(chars[i]) + 1)
      return chars.join('')
    }
    chars[i] = '0'
  }
  return `1${chars.join('')}`
}
