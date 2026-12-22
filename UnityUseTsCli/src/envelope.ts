/** What every Unity command does with the frame Unity answered (UnityCommandBase's
 * `EmitRawJsonIfEnabled` and `ProcessResponse`).
 *
 * --json: Unity's response is echoed byte for byte — unless it is a failure or
 * carries a structure the output contract renames. A failure is lifted into the
 * standard envelope, whatever shape Unity reported it in:
 *
 *   1. the legacy `{"Error": "..."}` (a handler exception, an unknown command, an
 *      oversized response)
 *   2. a top-level `success: false`
 *   3. a business failure inside `result` (`result.success` false, or a `result`
 *      with an `error` and no `success` guard: get_logs with a bad regex,
 *      execute_script's `errors[]`)
 *
 * The failure envelope is `{"id","success":false,"error":{"message","type",
 * "exit_code","retryable"},"_reminder":null}` with the response's other fields kept
 * after it (execute_script's errors / llm_hints stay readable). On success, two
 * contract transforms: `componentDetails[].property_entries` becomes `properties`
 * (a structured array in place of concatenated text) and `children_summary` becomes
 * `children`. A failure sets exit code 1.
 *
 * A rewritten response is written the way JsonElement.WriteTo writes through an
 * Utf8JsonWriter: compact, numbers as they came, strings re-escaped with the
 * relaxed encoder. An untouched one is printed as it arrived.
 *
 * Text mode: `_reminder` goes to stderr (never into the data stream), a top-level
 * failure becomes an error line, and the command stops. */

import type { RunContext } from './context.ts'
import { writeError } from './context.ts'
import { EXIT_UNITY } from './exitCodes.ts'
import { JsonElement } from './jsonElement.ts'
import type { ValueKind } from './jsonElement.ts'
import { quote } from './jsonText.ts'
import type { Encoder } from './jsonText.ts'

export interface ResponseFailure {
  readonly message: string
  readonly type: string
}

/** JSON mode: print the response and return true. False means "not JSON mode — render it as text". */
export function emitRawJson(ctx: RunContext, frame: string): boolean {
  if (!ctx.jsonMode) return false
  let root: JsonElement
  try {
    root = JsonElement.parse(frame)
  } catch {
    ctx.out(frame) // not JSON: printed as it is, for the caller to look at
    return true
  }
  if (root.kind !== 'object') {
    ctx.out(frame)
    return true
  }

  const failure = detectResponseFailure(root)
  if (failure === null && !resultNeedsTransform(root)) {
    ctx.out(frame)
    return true
  }
  if (failure !== null) ctx.exitCode = EXIT_UNITY
  ctx.out(writeNormalized(root, failure))
  return true
}

/** Text mode: the reminder to stderr, a top-level failure as an error. True = the
 * response was a failure (or not JSON at all) and the command must stop here. */
export function processResponse(ctx: RunContext, frame: string): boolean {
  try {
    const root = JsonElement.parse(frame)
    const reminder = root.get('_reminder')
    if (reminder.kind === 'string' && reminder.getString() !== '') ctx.err(reminder.getString(), 'dim')

    if (root.get('success').kind === 'false') {
      if (root.has('error')) writeError(ctx, extractErrorMessage(root.get('error')), 'unity')
      return true
    }
    return false
  } catch {
    // Printed as "success with garbled content" before: the corruption was disguised.
    const head = frame.length > 120 ? `${frame.slice(0, 120)}...` : frame
    writeError(ctx, `Unity response is not valid JSON: ${head}`, 'protocol')
    return true
  }
}

/** The message of an `error` value: a string, or an object with a `message`. */
export function extractErrorMessage(error: JsonElement): string {
  if (error.kind === 'object') return stringProperty(error, 'message') ?? 'Unknown error'
  if (error.kind === 'string') return error.getString()
  return 'Unknown error'
}

export function stringProperty(element: JsonElement, name: string): string | null {
  const property = element.get(name)
  return property.kind === 'string' ? property.getString() : null
}

/** The three failure shapes, decided once: the legacy `{"Error": "..."}`, a
 * top-level `success: false`, and a business failure inside `result`. The --json
 * normalization and the text-mode renderers of commands that read `result`
 * themselves (get_logs) must agree on it — two modes with opposite conclusions on
 * one response is a contract break. */
export function detectResponseFailure(root: JsonElement): ResponseFailure | null {
  const legacy = root.get('Error')
  if (legacy.kind === 'string') return { message: legacy.getString(), type: 'unity' }

  if (root.get('success').kind === 'false') {
    return { message: extractErrorMessageFrom(root) ?? 'command failed', type: extractErrorTypeFrom(root) ?? 'unity' }
  }

  const result = root.get('result')
  if (result.kind === 'object') {
    const businessSuccess = result.get('success')
    let businessFail = businessSuccess.kind === 'false'
    if (!businessFail && businessSuccess.kind === 'undefined') {
      // A Runtime Player's `{error: ...}` return has no success field to guard it
      const resultError = result.get('error')
      businessFail = resultError.kind !== 'undefined' && resultError.kind !== 'null'
    }
    if (businessFail) {
      return {
        message: extractErrorMessageFrom(result) ?? extractResultMessage(result) ?? extractFirstError(result) ?? 'command failed',
        type: extractErrorTypeFrom(result) ?? 'unity',
      }
    }
  }
  return null
}

/** The flat message field of a business result (run_tests' synchronous refusal, play_mode's). */
function extractResultMessage(element: JsonElement): string | null {
  return stringProperty(element, 'message')
}

/** `error.type` (a string inside the error object) or `error_type` (Unity's slot for a pre-check refusal). */
function extractErrorTypeFrom(element: JsonElement): string | null {
  const error = element.get('error')
  if (error.kind === 'string') return null // a bare old-style error carries no type
  if (error.kind === 'object') {
    const type = stringProperty(error, 'type')
    if (type !== null) return type
  }
  const errorType = element.get('error_type')
  return errorType.kind === 'string' ? errorType.getString() : null
}

function extractErrorMessageFrom(element: JsonElement): string | null {
  const error = element.get('error')
  if (error.kind === 'string') return error.getString()
  if (error.kind === 'object') return stringProperty(error, 'message')
  return null
}

/** The execute_script style: the first `errors[].message` that says anything. */
function extractFirstError(result: JsonElement): string | null {
  const errors = result.get('errors')
  if (errors.kind !== 'array') return null
  for (const error of errors.items()) {
    const message = stringProperty(error, 'message')
    if (message !== null && message !== '') return message
  }
  return null
}

function resultNeedsTransform(root: JsonElement): boolean {
  const result = root.get('result')
  if (result.kind !== 'object') return false
  if (result.has('children_summary')) return true
  const details = result.get('componentDetails')
  if (details.kind === 'array') {
    for (const detail of details.items()) {
      if (detail.get('property_entries').kind !== 'undefined') return true
    }
  }
  return false
}

// ── the rewrite ────────────────────────────────────────────────────────────────

function writeNormalized(root: JsonElement, failure: ResponseFailure | null): string {
  const out: string[] = ['{']
  if (failure !== null) {
    // Fixed envelope order: id / success / error / _reminder; the response's own fields follow
    out.push(`"id":${root.has('id') ? writeValue(root.get('id')) : 'null'}`)
    out.push(
      `,"success":false,"error":{"message":${quote(failure.message, 'relaxed')},"type":${quote(failure.type, 'relaxed')}`
      + `,"exit_code":${EXIT_UNITY},"retryable":false}`,
    )
    for (const [name, value] of root.properties()) {
      if (name === 'id' || name === 'success' || name === 'error' || name === 'Error' || name === '_reminder') continue
      out.push(`,${quote(name, 'relaxed')}:${writeValueTransformed(value)}`)
    }
    out.push(`,"_reminder":null`)
  } else {
    const members = root.properties().map(([name, value]) => `${quote(name, 'relaxed')}:${writeValueTransformed(value)}`)
    out.push(members.join(','))
  }
  out.push('}')
  return out.join('')
}

/** A value as JsonElement.WriteTo writes it: structure rebuilt without whitespace,
 * strings re-escaped, numbers and literals as they came. */
function writeValue(element: JsonElement, encoder: Encoder = 'relaxed'): string {
  switch (element.kind) {
    case 'string':
      return quote(element.getString(), encoder)
    case 'object': {
      const members = element.properties().map(([name, value]) => `${quote(name, encoder)}:${writeValue(value, encoder)}`)
      return `{${members.join(',')}}`
    }
    case 'array':
      return `[${element.items().map((item) => writeValue(item, encoder)).join(',')}]`
    case 'undefined':
      throw new TypeError('an absent property has nothing to write')
    default:
      return element.raw
  }
}

/** A value copied into a document this side writes with the DEFAULT encoder
 * (await_log's under --json): the same rewrite, with the stricter escaping — a `+`
 * becomes `\u002B`, a non-ASCII letter `\uXXXX`. */
export function writeValueDefaultEncoded(element: JsonElement): string {
  return writeValue(element, 'default')
}

/** The document as JsonSerializer.Serialize<JsonElement>(element, options) writes it
 * with WriteIndented (profile_analyze prints the whole analysis this way): two spaces
 * per level, `"key": value`, an empty array `[]` and an empty object `{}`, strings
 * through the default encoder, numbers and the rest as they came. A string with a
 * lone surrogate cannot be written — {@link JsonElement.getString} refuses it. */
export function stringifyElementIndented(element: JsonElement, encoder: Encoder = 'default'): string {
  return writeValueIndented(element, encoder, '')
}

function writeValueIndented(element: JsonElement, encoder: Encoder, pad: string): string {
  const inner = `${pad}  `
  switch (element.kind) {
    case 'object': {
      const members = element.properties()
      if (members.length === 0) return '{}'
      const lines = members.map(([name, value]) => `${inner}${quote(name, encoder)}: ${writeValueIndented(value, encoder, inner)}`)
      return `{\n${lines.join(',\n')}\n${pad}}`
    }
    case 'array': {
      const items = element.items()
      if (items.length === 0) return '[]'
      return `[\n${items.map((item) => `${inner}${writeValueIndented(item, encoder, inner)}`).join(',\n')}\n${pad}]`
    }
    default:
      return writeValue(element, encoder)
  }
}

/** The two contract transforms of a successful response; everything else as it is. */
function writeValueTransformed(element: JsonElement): string {
  if (element.kind !== 'object') return writeValue(element)
  const hasChildrenSummary = element.has('children_summary')
  const componentDetails = element.get('componentDetails')
  if (!hasChildrenSummary && componentDetails.kind !== 'array') return writeValue(element)

  const members = element.properties().map(([name, value]) => {
    if (name === 'children_summary') return `"children":${writeValue(value)}`
    if (name === 'componentDetails' && value.kind === 'array') {
      return `"componentDetails":[${value.items().map(writeComponentDetailTransformed).join(',')}]`
    }
    return `${quote(name, 'relaxed')}:${writeValue(value)}`
  })
  return `{${members.join(',')}}`
}

/** `property_entries` takes the place of the concatenated `properties` text — as `properties`, at the end. */
function writeComponentDetailTransformed(detail: JsonElement): string {
  const entries = detail.kind === 'object' ? detail.get('property_entries') : JsonElement.UNDEFINED
  if (entries.kind !== 'array') return writeValue(detail)
  const members = detail
    .properties()
    .filter(([name]) => name !== 'properties' && name !== 'property_entries')
    .map(([name, value]) => `${quote(name, 'relaxed')}:${writeValue(value)}`)
  members.push(`"properties":${writeValue(entries)}`)
  return `{${members.join(',')}}`
}

// ── reading values the way the C# renderers do ─────────────────────────────────
