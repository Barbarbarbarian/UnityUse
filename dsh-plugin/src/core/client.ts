/** Stateless request client — the ONLY way this plugin talks to Unity.
 *
 * Deliberately mirrors the CLI's lifecycle: connect → send → receive → close,
 * one command per connection. The Editor pipe is single-instance
 * (`maxNumberOfServerInstances: 1`), so holding a connection open would starve
 * CLI/MCP clients. "Real-time feel" in UI comes from short polls, never a held
 * connection.
 *
 * Transport is injected (see `Transport`), keeping this module free of Node
 * and DSH imports so the whole `core/` tree can be extracted into a
 * standalone client package later.
 */

import { encodeFrame, FrameReader, ProtocolError } from './protocol.ts'
import { makeRequest, makeRequestWith, parseResponse, legacyErrorMessage, UnityUseError } from './envelope.ts'
import type { CommandRequest, CommandResponse } from './envelope.ts'
import type { ConnectionTarget } from './connection.ts'

/** Byte duplex the host runtime provides (see `src/node/transport.ts`). */
export interface Transport {
  connect(target: ConnectionTarget): Promise<void>
  write(bytes: Uint8Array): Promise<void>
  /** Resolves with the next bytes, or undefined when the peer closed. */
  read(): Promise<Uint8Array | undefined>
  close(): void
}

export const DEFAULT_TIMEOUT_MS = 60_000

/** Options for one stateless request. */
export interface RequestOptions {
  /** Hard deadline for connect + round trip. Default 60 s. */
  timeoutMs?: number
  /** Abort signal (e.g. a DSH tool-call cancellation). */
  signal?: AbortSignal
}

class FailFast<T> {
  readonly promise: Promise<T>
  private fail: ((reason: unknown) => void) | undefined

  constructor() {
    this.promise = new Promise<T>((resolve, reject) => {
      // Resolve path is consumed by the caller via `this.promise`; keep reject
      // for the timeout/abort fast path.
      this.fail = reject
      void resolve
    })
  }

  reject(reason: unknown): void {
    this.fail?.(reason)
  }
}

/** Run one command against Unity over a fresh connection; resolves `result` or throws `UnityUseError`. */
export async function request(
  transport: Transport,
  target: ConnectionTarget,
  req: CommandRequest,
  options: RequestOptions = {},
): Promise<unknown> {
  const response = await requestFull(transport, target, req, options)
  if (!response.success) {
    throw new UnityUseError('unity', response.error.message, response.error.code)
  }
  return response.result
}

/** Parameterless variant of {@link request}. */
export function requestCommand(
  transport: Transport,
  target: ConnectionTarget,
  command: string,
  options?: RequestOptions,
): Promise<unknown> {
  return request(transport, target, makeRequest(command), options)
}

/** Variant of {@link request} taking a parameter object. */
export function requestWith(
  transport: Transport,
  target: ConnectionTarget,
  command: string,
  parameters: object,
  options?: RequestOptions,
): Promise<unknown> {
  return request(transport, target, makeRequestWith(command, parameters), options)
}

/** Like {@link request} but returns the full envelope (caller inspects success itself). */
export async function requestFull(
  transport: Transport,
  target: ConnectionTarget,
  req: CommandRequest,
  options: RequestOptions = {},
): Promise<CommandResponse> {
  const timeoutMs = options.timeoutMs ?? DEFAULT_TIMEOUT_MS
  const failFast = new FailFast<CommandResponse>()

  const timer = setTimeout(
    () => failFast.reject(new UnityUseError('timeout', `${req.command} timed out after ${timeoutMs}ms`)),
    timeoutMs,
  )
  const onAbort = () => failFast.reject(new UnityUseError('cli', `${req.command} cancelled`))
  options.signal?.addEventListener('abort', onAbort, { once: true })

  const roundTrip = (async (): Promise<CommandResponse> => {
    try {
      await transport.connect(target)
    } catch (error) {
      throw new UnityUseError('connection', `cannot connect ${describe(target)}: ${message(error)}`)
    }
    try {
      await transport.write(encodeFrame(JSON.stringify(req)))
      const reader = new FrameReader()
      for (;;) {
        const chunk = await transport.read()
        if (chunk === undefined) {
          throw new UnityUseError('connection', `connection closed before ${req.command} answered`)
        }
        for (const json of reader.push(chunk)) {
          const response = parseResponse(json)
          if (response === undefined) {
            // Legacy {"Error": "..."} frames (handler exception / unknown command /
            // oversized response) carry no id — synthesize one from the request.
            const legacy = legacyErrorMessage(json)
            if (legacy !== undefined) {
              return { id: req.id, success: false, error: { code: 'HANDLER_ERROR', message: legacy } }
            }
            throw new UnityUseError('protocol', `unparseable frame from Unity: ${json.slice(0, 120)}`)
          }
          if (response.id !== req.id) {
            // One-command connections must never see a foreign id: framing is broken.
            throw new UnityUseError('protocol', `response id ${response.id} does not match request ${req.id}`)
          }
          return response
        }
      }
    } catch (error) {
      if (error instanceof ProtocolError) throw new UnityUseError('protocol', error.message)
      if (error instanceof UnityUseError) throw error
      throw new UnityUseError('connection', `${req.command} failed: ${message(error)}`)
    } finally {
      transport.close()
    }
  })()

  try {
    return await Promise.race([roundTrip, failFast.promise])
  } finally {
    clearTimeout(timer)
    options.signal?.removeEventListener('abort', onAbort)
  }
}

function describe(target: ConnectionTarget): string {
  return target.kind === 'pipe' ? `pipe ${target.name}` : `tcp ${target.host}:${target.port}`
}

function message(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}
