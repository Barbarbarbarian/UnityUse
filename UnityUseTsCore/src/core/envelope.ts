/** Success/error envelope contract, mirrored from UnityUseCore `CommandModels`.
 *
 * Wire (UnityUseCore serializes with JsonNamingPolicy.SnakeCaseLower):
 *   request  { id, command, parameters_json }  — parameters_json is a JSON-encoded
 *             STRING; the C# property is `ParametersJson` but the snake_case
 *             policy renames it. A camelCase key is SILENTLY dropped by the
 *             server, so the key spelling here is contract-critical.
 *   response { id, success: true, result } | { id, success: false, error: { code, message } }
 *
 * The CLI layers a classification (`unity | connection | cli | protocol | timeout`) on
 * top for its stdout contract; `UnityUseError.type` reproduces that here so every
 * failure surfaces as a structured, typed value instead of an exception soup.
 *
 * Runtime-agnostic: no Node, no DSH imports.
 */

/** Request body for one UnityUse command (interface fields use the WIRE names). */
export interface CommandRequest {
  id: string
  command: string
  /** JSON-encoded parameter object, or omitted for parameterless commands. */
  parameters_json?: string
}

export type ErrorCode = string

/** Error as it travels on the wire. */
export interface WireError {
  code: ErrorCode
  message: string
}

/** One completed UnityUse response. */
export type CommandResponse =
  | { id: string; success: true; result?: unknown }
  | { id: string; success: false; error: WireError }

/** Failure classification, aligned with the CLI's `type` field. */
export type ErrorType = 'unity' | 'connection' | 'protocol' | 'timeout' | 'cli'

/** Exit-code parity with the CLI's typed exit codes (UnityUseCore ExitCodeMap,
 * locked there by tools/ExitCodeMappingTests.cs): code = f(error.type). The
 * plugin never process-exits — DSH-side consumers read these off UnityUseError
 * for the same "branch on the code, then on type" retry semantics. */
export const EXIT_CODES: Record<ErrorType, number> = {
  unity: 1,
  cli: 2,
  connection: 3,
  protocol: 4,
  timeout: 5,
}

/** Code-level retry guidance: connection/timeout can clear after the environment
 * recovers; the rest need a changed input first. */
export const RETRYABLE_TYPES: ReadonlySet<ErrorType> = new Set(['connection', 'timeout'])

/** Where a wire failure happened, for callers that word their own message
 * (the C# CLI's timeout error quotes both: Unity logs the dead response under
 * the request id, and `sentAt` is the only safe `--since` anchor for it). */
export interface WireFailureDetails {
  requestId?: string | undefined
  sentAt?: string | undefined
}

/** A structured failure — thrown by `request()`, never a bare string. */
export class UnityUseError extends Error {
  readonly type: ErrorType
  /** Wire error code when the failure came from Unity, else undefined. */
  readonly code: ErrorCode | undefined
  /** CLI-parity exit code derived from `type` (see EXIT_CODES). */
  readonly exitCode: number
  /** CLI-parity retry guidance derived from `type` (see RETRYABLE_TYPES). */
  readonly retryable: boolean
  /** Request the failure belongs to; undefined for failures that never reached the wire. */
  readonly requestId: string | undefined
  /** Local clock stamp taken right before that request was written (see `localRoundTrip`). */
  readonly sentAt: string | undefined

  constructor(type: ErrorType, message: string, code?: ErrorCode, details: WireFailureDetails = {}) {
    super(`[${type}] ${message}`)
    this.name = 'UnityUseError'
    this.type = type
    this.code = code
    this.exitCode = EXIT_CODES[type]
    this.retryable = RETRYABLE_TYPES.has(type)
    this.requestId = details.requestId
    this.sentAt = details.sentAt
  }
}

/** True when `value` parses as a well-formed CommandResponse. */
export function parseResponse(json: string): CommandResponse | undefined {
  let value: unknown
  try {
    value = JSON.parse(json)
  } catch {
    return undefined
  }
  if (typeof value !== 'object' || value === null || !('success' in value)) return undefined
  const record = value as Record<string, unknown>
  if (typeof record['id'] !== 'string' || typeof record['success'] !== 'boolean') return undefined
  if (record['success']) return { id: record['id'], success: true, result: record['result'] }
  const error = record['error']
  if (typeof error !== 'object' || error === null) return undefined
  const fields = error as Record<string, unknown>
  if (typeof fields['code'] !== 'string' || typeof fields['message'] !== 'string') return undefined
  return { id: record['id'], success: false, error: { code: fields['code'], message: fields['message'] } }
}

/** Legacy server failure: `{"Error": "..."}` — CommandHandler's catch-all for
 * handler exceptions, unknown commands, and oversized responses (serialized
 * without the snake_case policy, no id). The CLI accepts this shape; so do we.
 * @returns the error message, or undefined when the frame is not this shape. */
export function legacyErrorMessage(json: string): string | undefined {
  let value: unknown
  try {
    value = JSON.parse(json)
  } catch {
    return undefined
  }
  if (typeof value !== 'object' || value === null) return undefined
  const error = (value as Record<string, unknown>)['Error']
  return typeof error === 'string' && error !== '' ? error : undefined
}

/** Build a parameterless request. `id` must be unique per request. */
export function makeRequest(command: string): CommandRequest {
  return { id: newId(), command }
}

/** Build a request with a parameter object (encoded per the wire contract). */
export function makeRequestWith(command: string, parameters: object): CommandRequest {
  return { id: newId(), command, parameters_json: JSON.stringify(parameters) }
}

let counter = 0
function newId(): string {
  counter = (counter + 1) % Number.MAX_SAFE_INTEGER
  return `dsh-${Date.now().toString(36)}-${counter}`
}
