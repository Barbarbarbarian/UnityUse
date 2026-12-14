/** A parsed JSON document that remembers its own text — the C# CLI's `JsonElement`.
 *
 * The commands read Unity's response through `JsonDocument.Parse` and report three
 * things a plain `JSON.parse` cannot give back:
 *
 *   - the text of a value exactly as it stood in the document (`GetRawText()`):
 *     status prints a task's `result` verbatim, spaces and `\u0041` escapes included
 *   - number tokens as written (`1.0`, 20-digit ids): the `--json` pipeline copies
 *     them into its normalized output without turning them into doubles first
 *   - which reads are legal: `GetString()` on a number throws in C#, a command's
 *     catch-all prints the raw response instead, and the output differs
 *
 * So the same distinctions exist here, with the same names, and the ports stay
 * mechanical. Parsing is strict in the way JsonDocument is (no comments, no
 * trailing commas, at most 64 nested containers); on a violation it throws
 * {@link JsonSyntaxError}. A read that does not fit the value's kind throws
 * {@link JsonReadError} with the text of the C# exception — the one command that
 * prints it (list_addons) then says the same thing on both engines.
 */

import { INCOMPLETE_UTF16_MESSAGE } from './jsonText.ts'

export type ValueKind = 'object' | 'array' | 'string' | 'number' | 'true' | 'false' | 'null' | 'undefined'

/** The document is not JSON (JsonDocument's JsonException). */
export class JsonSyntaxError extends Error {
  readonly position: number

  constructor(message: string, position: number) {
    super(message)
    this.name = 'JsonSyntaxError'
    this.position = position
  }
}

/** What a read that does not fit the value's kind throws (JsonElement's
 * InvalidOperationException / FormatException). Hardly ever shown to a user: a
 * command's catch-all turns it into the raw response. */
export class JsonReadError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'JsonReadError'
  }
}

/** The document is 64 levels deep at most, as JsonDocument's reader is configured. */
const MAX_DEPTH = 64

/** Every read of the C# original except GetBoolean says "Operation is not valid"
 * for an absent property; the wrong-kind reads name both kinds. */
const UNDEFINED_MESSAGE = 'Operation is not valid due to the current state of the object.'
const NOT_INTEGER_MESSAGE = 'One of the identified items was in an invalid format.'

/** JsonElement.GetString() on a lone surrogate escape: the text is not a string yet. */
function requireCompleteUtf16(text: string): string {
  for (let i = 0; i < text.length; i++) {
    const code = text.charCodeAt(i)
    if (code >= 0xd800 && code <= 0xdbff) {
      const next = text.charCodeAt(i + 1)
      if (next >= 0xdc00 && next <= 0xdfff) {
        i++
        continue
      }
    } else if (code < 0xdc00 || code > 0xdfff) {
      continue
    }
    throw new JsonReadError(INCOMPLETE_UTF16_MESSAGE)
  }
  return text
}

export class JsonElement {
  /** A property that is not there. Its kind is 'undefined'; nothing else is known. */
  static readonly UNDEFINED: JsonElement = new JsonElement('undefined', '', null, null, null)

  readonly kind: ValueKind
  /** The value exactly as it stood in the document. Empty for an absent property. */
  readonly raw: string
  /** Object members in document order, duplicates included. */
  private readonly members: readonly (readonly [string, JsonElement])[] | null
  /** Array items. */
  private readonly elements: readonly JsonElement[] | null
  /** A string's value. */
  private readonly text: string | null

  constructor(
    kind: ValueKind,
    raw: string,
    members: readonly (readonly [string, JsonElement])[] | null,
    elements: readonly JsonElement[] | null,
    text: string | null,
  ) {
    this.kind = kind
    this.raw = raw
    this.members = members
    this.elements = elements
    this.text = text
  }

  /** The whole document. `text` must be a JSON value; the C# callers never see anything else. */
  static parse(text: string): JsonElement {
    return new Reader(text).document()
  }

  /** The value of `key`. Like JsonDocument.GetProperty it resolves duplicate keys
   * to the LAST one; an absent key gives {@link UNDEFINED}. */
  get(key: string): JsonElement {
    let found = JsonElement.UNDEFINED
    for (const [name, value] of this.objectMembers()) {
      if (name === key) found = value
    }
    return found
  }

  has(key: string): boolean {
    return this.get(key).kind !== 'undefined'
  }

  /** JsonElement's indexer / GetProperty: the key must be there — an absent one is
   * a KeyNotFoundException (its bare message names no key), whatever the command's
   * catch does with it. */
  property(key: string): JsonElement {
    const value = this.get(key)
    if (value.kind === 'undefined') throw new JsonReadError('The given key was not present in the dictionary.')
    return value
  }

  /** Object members in document order, duplicates included (EnumerateObject). */
  properties(): readonly (readonly [string, JsonElement])[] {
    return this.objectMembers()
  }

  /** Array items (EnumerateArray). */
  items(): readonly JsonElement[] {
    if (this.kind !== 'array') throw this.wrongKind('Array')
    return this.elements!
  }

  /** The number of items (GetArrayLength). */
  get length(): number {
    return this.items().length
  }

  /** Item `index`; past the end throws, as the indexer does. */
  at(index: number): JsonElement {
    const item = this.items()[index]
    if (item === undefined) throw new JsonReadError('Index is out of range.')
    return item
  }

  /** GetString() on a value known to be a string. */
  getString(): string {
    if (this.kind !== 'string') throw this.wrongKind('String')
    return requireCompleteUtf16(this.text!)
  }

  /** GetString() where C# calls it unchecked: a JSON null reads as null. */
  readString(): string | null {
    if (this.kind === 'null') return null
    return this.getString()
  }

  /** A string's UTF-16 text, a lone surrogate included — what a C# `string` holds
   * when it was deserialized rather than read (script arguments). Null unless a string. */
  decodedText(): string | null {
    return this.kind === 'string' ? this.text! : null
  }

  getBoolean(): boolean {
    if (this.kind !== 'true' && this.kind !== 'false') {
      // The one read that names the kinds even for an absent property
      throw new JsonReadError(
        this.kind === 'undefined'
          ? "The requested operation requires an element of type 'Boolean', but the target element has type 'Undefined'."
          : this.wrongKind('Boolean').message,
      )
    }
    return this.kind === 'true'
  }

  /** A number as a double. What overflows is ±Infinity, as everywhere. */
  getDouble(): number {
    return Number(this.numberRaw())
  }

  /** A number narrowed to single precision (GetSingle). */
  getSingle(): number {
    return Math.fround(Number(this.numberRaw()))
  }

  /** An integer written as one and within int32 (GetInt32): "1e3", "1.5" and "1.0" all throw. */
  getInt32(): number {
    const value = this.getInt64()
    if (value < -2147483648n || value > 2147483647n) throw new JsonReadError(NOT_INTEGER_MESSAGE)
    return Number(value)
  }

  getInt64(): bigint {
    const raw = this.numberRaw()
    if (!/^-?\d+$/.test(raw)) throw new JsonReadError(NOT_INTEGER_MESSAGE)
    const value = BigInt(raw)
    if (value < -9223372036854775808n || value > 9223372036854775807n) throw new JsonReadError(NOT_INTEGER_MESSAGE)
    return value
  }

  private numberRaw(): string {
    if (this.kind !== 'number') throw this.wrongKind('Number')
    return this.raw
  }

  private objectMembers(): readonly (readonly [string, JsonElement])[] {
    if (this.kind !== 'object') throw this.wrongKind('Object')
    return this.members!
  }

  /** JsonElement.ToString(): a string's value, the literals True / False, a null or an
   * absent value as nothing, everything else as its raw text. */
  toString(): string {
    switch (this.kind) {
      case 'string':
        return this.getString()
      case 'true':
        return 'True'
      case 'false':
        return 'False'
      case 'null':
      case 'undefined':
        return ''
      default:
        return this.raw
    }
  }

  private wrongKind(expected: string): JsonReadError {
    if (this.kind === 'undefined') return new JsonReadError(UNDEFINED_MESSAGE)
    return new JsonReadError(
      `The requested operation requires an element of type '${expected}', but the target element has type '${kindName(this.kind)}'.`,
    )
  }
}

/** JsonValueKind.ToString(). */
function kindName(kind: ValueKind): string {
  return kind === 'object' ? 'Object' : kind === 'array' ? 'Array' : kind === 'string' ? 'String' : kind === 'number' ? 'Number' : kind === 'true' ? 'True' : kind === 'false' ? 'False' : kind === 'null' ? 'Null' : 'Undefined'
}

const NUMBER = /-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?/y

/** A strict recursive-descent reader that notes where every value starts and ends. */
class Reader {
  private at = 0
  private readonly text: string

  constructor(text: string) {
    this.text = text
  }

  document(): JsonElement {
    this.skipSpace()
    const value = this.value(0)
    this.skipSpace()
    if (this.at !== this.text.length) this.fail('trailing content')
    return value
  }

  private value(depth: number): JsonElement {
    // The document itself is level 0: 64 nested containers parse, the 65th does not
    const head = this.text[this.at]
    if (depth >= MAX_DEPTH && (head === '{' || head === '[')) this.fail('too deep')
    const start = this.at
    switch (head) {
      case '{': {
        this.at++
        const members: [string, JsonElement][] = []
        this.skipSpace()
        let closed = false
        if (this.text[this.at] === '}') {
          this.at++
          closed = true
        }
        while (!closed) {
          const name = this.stringToken()
          this.skipSpace()
          if (this.text[this.at] !== ':') this.fail("expected ':'")
          this.at++
          this.skipSpace()
          members.push([name, this.value(depth + 1)])
          this.skipSpace()
          const next = this.text[this.at]
          if (next === ',') {
            this.at++
            this.skipSpace()
          } else if (next === '}') {
            this.at++
            closed = true
          } else {
            this.fail("expected ',' or '}'")
          }
        }
        return new JsonElement('object', this.text.slice(start, this.at), members, null, null)
      }
      case '[': {
        this.at++
        const elements: JsonElement[] = []
        this.skipSpace()
        let closed = false
        if (this.text[this.at] === ']') {
          this.at++
          closed = true
        }
        while (!closed) {
          elements.push(this.value(depth + 1))
          this.skipSpace()
          const next = this.text[this.at]
          if (next === ',') {
            this.at++
            this.skipSpace()
          } else if (next === ']') {
            this.at++
            closed = true
          } else {
            this.fail("expected ',' or ']'")
          }
        }
        return new JsonElement('array', this.text.slice(start, this.at), null, elements, null)
      }
      case '"': {
        const value = this.stringToken()
        return new JsonElement('string', this.text.slice(start, this.at), null, null, value)
      }
      case 't':
        this.literal('true')
        return new JsonElement('true', 'true', null, null, null)
      case 'f':
        this.literal('false')
        return new JsonElement('false', 'false', null, null, null)
      case 'n':
        this.literal('null')
        return new JsonElement('null', 'null', null, null, null)
      default: {
        if (head === '-' || (head !== undefined && head >= '0' && head <= '9')) {
          NUMBER.lastIndex = this.at
          const match = NUMBER.exec(this.text)
          if (match === null) this.fail('not a number')
          this.at += match[0].length
          return new JsonElement('number', match[0], null, null, null)
        }
        return this.fail('unexpected character')
      }
    }
  }

  /** A string literal at `at`: its value, decoded exactly as any JSON reader would. */
  private stringToken(): string {
    if (this.text[this.at] !== '"') this.fail('expected a string')
    const start = this.at
    let cursor = this.at + 1
    for (;;) {
      const code = this.text.charCodeAt(cursor)
      if (Number.isNaN(code)) this.fail('unterminated string')
      if (code === 0x5c) {
        cursor += 2
      } else if (code === 0x22) {
        break
      } else {
        cursor++
      }
    }
    const token = this.text.slice(start, cursor + 1)
    let value: string
    try {
      // JSON.parse is the reference for escapes, control characters and lone surrogates
      value = JSON.parse(token) as string
    } catch {
      return this.fail('bad string')
    }
    this.at = cursor + 1
    return value
  }

  private literal(word: string): void {
    if (!this.text.startsWith(word, this.at)) this.fail('bad literal')
    this.at += word.length
  }

  private skipSpace(): void {
    while (this.at < this.text.length) {
      const code = this.text.charCodeAt(this.at)
      if (code === 0x20 || code === 0x09 || code === 0x0a || code === 0x0d) this.at++
      else break
    }
  }

  private fail(message: string): never {
    throw new JsonSyntaxError(`${message} at ${this.at}`, this.at)
  }
}
