/** JSON text the way System.Text.Json writes it.
 *
 * The C# CLI never echoes a document it built itself through JSON.stringify —
 * it goes through System.Text.Json with one of two encoders, and a consumer that
 * compares engines byte for byte sees the difference:
 *
 *   default   (help --json, version --json, local failure envelopes) also escapes
 *             " & ' + < > ` and every non-ASCII code unit, as \uXXXX with UPPER-case hex
 *   relaxed   (normalized Unity responses) leaves all of that alone
 *
 * Both keep control characters escaped (\b \f \n \r \t short forms, \u00XX otherwise,
 * including DEL) and both write a lone surrogate as the escape \uFFFD.
 *
 * Numbers that came off the wire are carried as {@link RawNumber} so a response
 * value survives a rewrite exactly as Unity wrote it — "1.0" must not become "1",
 * and a 20-digit id must not lose its last digits to a double.
 *
 * Output is always indented (two spaces, `\n` between lines) because every
 * serializer option in the C# CLI sets WriteIndented.
 */

/** Which System.Text.Json encoder to mirror. */
export type Encoder = 'default' | 'relaxed'

/** A JSON number kept as the exact text it was written in ("1.0", "1E+05", "12345678901234567890"). */
export class RawNumber {
  readonly raw: string

  constructor(raw: string) {
    this.raw = raw
  }
}

export function stringifyJson(value: unknown, encoder: Encoder = 'default'): string {
  const parts: string[] = []
  writeValue(parts, value, encoder, 0)
  return parts.join('')
}

function writeValue(parts: string[], value: unknown, encoder: Encoder, depth: number): void {
  if (value === null || value === undefined) {
    parts.push('null')
    return
  }
  if (value instanceof RawNumber) {
    parts.push(value.raw)
    return
  }
  switch (typeof value) {
    case 'boolean':
      parts.push(value ? 'true' : 'false')
      return
    case 'number':
      parts.push(numberText(value))
      return
    case 'string':
      parts.push(quote(value, encoder))
      return
    case 'object':
      break
    default:
      throw new TypeError(`cannot write a JSON value of type ${typeof value}`)
  }

  const pad = '  '.repeat(depth)
  const innerPad = `${pad}  `
  if (Array.isArray(value)) {
    if (value.length === 0) {
      parts.push('[]')
      return
    }
    parts.push('[\n')
    value.forEach((item, index) => {
      parts.push(innerPad)
      writeValue(parts, item, encoder, depth + 1)
      parts.push(index < value.length - 1 ? ',\n' : '\n')
    })
    parts.push(pad, ']')
    return
  }

  const entries = Object.entries(value).filter(([, item]) => item !== undefined)
  if (entries.length === 0) {
    parts.push('{}')
    return
  }
  parts.push('{\n')
  entries.forEach(([key, item], index) => {
    parts.push(innerPad, quote(key, encoder), ': ')
    writeValue(parts, item, encoder, depth + 1)
    parts.push(index < entries.length - 1 ? ',\n' : '\n')
  })
  parts.push(pad, '}')
}

/** A number this side produced. Only the small integers and ordinary doubles of
 * self-built documents go through here; wire numbers arrive as RawNumber. */
function numberText(value: number): string {
  if (!Number.isFinite(value)) throw new TypeError(`cannot write the non-finite number ${value}`)
  return String(value)
}

const HEX_SPECIAL = new Set([0x26, 0x27, 0x2b, 0x3c, 0x3e, 0x60])

function quote(text: string, encoder: Encoder): string {
  let out = '"'
  for (let i = 0; i < text.length; i++) {
    const code = text.charCodeAt(i)
    switch (code) {
      case 0x22: out += encoder === 'default' ? '\\u0022' : '\\"'; continue
      case 0x5c: out += '\\\\'; continue
      case 0x08: out += '\\b'; continue
      case 0x0c: out += '\\f'; continue
      case 0x0a: out += '\\n'; continue
      case 0x0d: out += '\\r'; continue
      case 0x09: out += '\\t'; continue
      default: break
    }
    if (code >= 0xd800 && code <= 0xdfff) {
      // A well-formed pair is two code units (escaped separately by the default
      // encoder, raw under the relaxed one); a lone one is written as the escape \uFFFD.
      const next = text.charCodeAt(i + 1)
      if (code <= 0xdbff && next >= 0xdc00 && next <= 0xdfff) {
        out += encoder === 'default' ? unicodeEscape(code) + unicodeEscape(next) : text[i]! + text[i + 1]!
        i++
      } else {
        out += '\\uFFFD'
      }
      continue
    }
    if (code < 0x20 || code === 0x7f || (encoder === 'default' && (code >= 0x80 || HEX_SPECIAL.has(code)))) {
      out += unicodeEscape(code)
      continue
    }
    out += text[i]!
  }
  return `${out}"`
}

const unicodeEscape = (code: number): string => `\\u${code.toString(16).toUpperCase().padStart(4, '0')}`
