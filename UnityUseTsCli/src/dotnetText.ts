/** C#'s text rules where JavaScript's differ — by a character class, a calendar or
 * a format it never had. Each function says what it mirrors; the expected values in
 * tests/dotnetText.test.ts were read off the runtime the C# engine bundles. */

/** char.IsWhiteSpace (Unicode White_Space). JavaScript's `\s` differs at both ends:
 * it also takes U+FEFF and it misses U+0085. */
export function isDotNetWhiteSpace(code: number): boolean {
  return (
    (code >= 0x09 && code <= 0x0d) || code === 0x20 || code === 0x85 || code === 0xa0 || code === 0x1680
    || (code >= 0x2000 && code <= 0x200a) || code === 0x2028 || code === 0x2029 || code === 0x202f || code === 0x205f
    || code === 0x3000
  )
}

/** string.Trim(). */
export function dotnetTrim(text: string): string {
  let start = 0
  let end = text.length
  while (start < end && isDotNetWhiteSpace(text.charCodeAt(start))) start++
  while (end > start && isDotNetWhiteSpace(text.charCodeAt(end - 1))) end--
  return text.slice(start, end)
}

/** string.TrimEnd() — the end of a log line keeps its leading indentation. */
export function dotnetTrimEnd(text: string): string {
  let end = text.length
  while (end > 0 && isDotNetWhiteSpace(text.charCodeAt(end - 1))) end--
  return text.slice(0, end)
}

/** string.IsNullOrWhiteSpace. */
export function isNullOrWhiteSpace(text: string | null | undefined): boolean {
  if (text === null || text === undefined) return true
  for (let i = 0; i < text.length; i++) {
    if (!isDotNetWhiteSpace(text.charCodeAt(i))) return false
  }
  return true
}

const NUMBER_WHITE = /^[ \t\n\v\f\r]+|[ \t\n\v\f\r]+$/g

/** The white space the NUMBER parsers skip at both ends of their input — a narrower
 * set than char.IsWhiteSpace: the space and the controls U+0009-U+000D, nothing
 * else. int.TryParse(" 123\u00A0") fails; bool.TryParse(" true\u00A0") does not
 * (that one trims the string first). */
export function trimNumberWhite(text: string): string {
  return text.replace(NUMBER_WHITE, '')
}

const SINGLE_FLOAT = /^([+-]?)((?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?|nan|infinity)$/i

/** float.TryParse with NumberStyles.Float and the invariant culture — how the
 * coordinates of `--at=x,y` / `--pos=x,y` are read. The grammar: an optional sign,
 * a mantissa with digits before or after the point, an optional exponent — or NaN /
 * Infinity in any spelling of the case. A value out of the single's range parses
 * all the same, as ±Infinity; one far below it as (signed) zero. */
export function tryParseSingle(text: string): number | undefined {
  const match = SINGLE_FLOAT.exec(trimNumberWhite(text))
  if (match === null) return undefined
  const sign = match[1]!
  const body = match[2]!.toLowerCase()
  if (body === 'nan') return Number.NaN
  if (body === 'infinity') return sign === '-' ? Number.NEGATIVE_INFINITY : Number.POSITIVE_INFINITY
  // Narrowed through a double: correctly rounded unless a decimal sits within a
  // double's own rounding error of two singles' midpoint
  const value = Math.fround(Number(body))
  return sign === '-' ? -value : value
}

// ── timestamps ─────────────────────────────────────────────────────────────────

const ISO_8601 = /^(?:(\d{4})-(\d{2})(?:-(\d{2})(?:[Tt ](\d{2}):(\d{2})(?::(\d{2})(?:\.(\d{1,7}))?)?(?:([Zz])|([+-])(\d{2}):(\d{2}))?)?)?)$/
const MONTH_DAYS = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31]

function isLeapYear(year: number): boolean {
  return year % 4 === 0 && (year % 100 !== 0 || year % 400 === 0)
}

/** DateTime.TryParse for ISO 8601 — the format every timestamp in this protocol has
 * (the envelope `timestamp`, a log entry's, a task's). The result is what DateTime
 * holds and what a comparison of two reads: the LOCAL wall clock in .NET ticks
 * (100 ns), so two timestamps that differ only below the millisecond are still told
 * apart. A timestamp with an offset is converted to the machine's zone first; one
 * without is taken as it stands (DateTime.Unspecified).
 *
 * What DateTime.TryParse also takes — the culture's own date formats ("10/30/2026",
 * "Oct 30, 2026") — is refused here: those are not ISO 8601 and differ per machine. */
export function tryParseTimestamp(text: string): bigint | null {
  const match = ISO_8601.exec(dotnetTrim(text))
  if (match === null) return null
  const [
    , yearText, monthText, dayText = '01', hourText = '00', minuteText = '00', secondText = '00', fraction = '',
    zulu, sign, offsetHourText = '0', offsetMinuteText = '0',
  ] = match
  const year = Number(yearText)
  const month = Number(monthText)
  const day = Number(dayText)
  const hour = Number(hourText)
  const minute = Number(minuteText)
  const second = Number(secondText)
  const leapExtra = month === 2 && isLeapYear(year) ? 1 : 0
  if (
    year < 1 || month < 1 || month > 12 || day < 1 || day > MONTH_DAYS[month - 1]! + leapExtra
    || hour > 23 || minute > 59 || second > 59
    // an offset is within fourteen hours, to the minute
    || Number(offsetHourText) > 14 || Number(offsetMinuteText) > 59 || (Number(offsetHourText) === 14 && Number(offsetMinuteText) !== 0)
  ) {
    return null
  }
  // The time is always spelled out here: a date-only form would be read as UTC, a
  // date-time form without offset as local time
  const offset = zulu !== undefined ? 'Z' : sign !== undefined ? `${sign}${offsetHourText}:${offsetMinuteText}` : ''
  // (spelled with the time: a date alone would be read as UTC, a time alone as local)
  const milliseconds = Date.parse(`${yearText}-${monthText}-${dayText}T${hourText}:${minuteText}:${secondText}${offset}`)
  if (Number.isNaN(milliseconds)) return null
  // Date.parse gives the instant; the wall clock of the machine's zone at it is what .NET keeps
  const wallClock = milliseconds - new Date(milliseconds).getTimezoneOffset() * 60_000
  return BigInt(wallClock) * 10_000n + BigInt(fraction.padEnd(7, '0'))
}
