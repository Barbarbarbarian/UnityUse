/** Request client — the ONLY way the TypeScript clients talk to Unity.
 *
 * Two shapes over one exchange:
 *   - the stateless helpers (`request` / `requestFull` / `requestRaw`):
 *     connect → send → receive → close, one command per connection. The Editor
 *     pipe is single-instance (`maxNumberOfServerInstances: 1`), so holding a
 *     connection open would starve CLI/MCP clients; "real-time feel" in UI
 *     comes from short polls, never a held connection.
 *   - `openSession`: one connection that answers several requests in turn, for
 *     flows that must stay on the wire (a ping, a token challenge, then the
 *     command — see the C# ConnectionManager's TCP pairing handshake).
 *
 * Transport is injected (see `Transport`), keeping this module free of Node
 * and host-framework imports.
 */

import { encodeFrame, FrameReader, ProtocolError } from './protocol.ts'
import { makeRequest, makeRequestWith, parseResponse, legacyErrorMessage, UnityUseError } from './envelope.ts'
import type { CommandRequest, CommandResponse, WireFailureDetails } from './envelope.ts'
import type { ConnectionTarget } from './connection.ts'
import { localRoundTrip } from './time.ts'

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
  /** Abort signal (e.g. a host tool-call cancellation). */
  signal?: AbortSignal
}

/** One answered request, exactly as it came off the wire. */
export interface RawCommandResponse {
  /** The response frame verbatim (UTF-8 JSON text) — never re-serialized. */
  json: string
  response: CommandResponse
  /** The request these data belong to. */
  request: CommandRequest
  /** Local clock stamp taken right before the request was written. */
  sentAt: string
}

/** An open connection answering one request at a time. */
export interface Session {
  /** Send one request and wait for its frame. A failed exchange closes the
   * session: the connection's framing is unknown afterwards, and a late frame
   * would otherwise pass for the next request's answer. */
  send(req: CommandRequest, options?: SessionSendOptions): Promise<RawCommandResponse>
  /** Tear the connection down (idempotent). */
  close(): void
}

/** Per-request options inside a session. The connect phase is already over,
 * so there is no combined deadline — only this round trip is timed. */
export interface SessionSendOptions {
  timeoutMs?: number
  signal?: AbortSignal
}

export interface OpenSessionOptions {
  /** Abort signal for the connect phase. */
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

/** Local stamp of the moment the request hits the wire. The timeout/abort
 * rejectors run outside the exchange and read it through this box. */
interface SentStamp {
  sentAt: string | undefined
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
  return (await requestRaw(transport, target, req, options)).response
}

/** Like {@link requestFull} but also hands back the frame verbatim plus the
 * request stamps — what a CLI needs to echo Unity's response byte for byte. */
export async function requestRaw(
  transport: Transport,
  target: ConnectionTarget,
  req: CommandRequest,
  options: RequestOptions = {},
): Promise<RawCommandResponse> {
  const timeoutMs = options.timeoutMs ?? DEFAULT_TIMEOUT_MS
  const stamp: SentStamp = { sentAt: undefined }
  const details = (): WireFailureDetails => ({ requestId: req.id, sentAt: stamp.sentAt })
  const failFast = new FailFast<RawCommandResponse>()

  const timer = setTimeout(
    () => failFast.reject(new UnityUseError('timeout', `${req.command} timed out after ${timeoutMs}ms`, undefined, details())),
    timeoutMs,
  )
  const onAbort = () => failFast.reject(new UnityUseError('cli', `${req.command} cancelled`, undefined, details()))
  options.signal?.addEventListener('abort', onAbort, { once: true })

  const roundTrip = (async (): Promise<RawCommandResponse> => {
    const connection = await dial(transport, target)
    try {
      // No timer of its own: the outer deadline covers connect + round trip.
      return await exchange(transport, connection, req, {}, stamp)
    } finally {
      connection.close()
    }
  })()

  try {
    return await Promise.race([roundTrip, failFast.promise])
  } finally {
    clearTimeout(timer)
    options.signal?.removeEventListener('abort', onAbort)
    // A lost race (timeout/abort) leaves the read pending forever — without
    // this the socket only went away when the peer closed or the process exited.
    transport.close()
  }
}

/** Open a connection for several requests in turn. Close it when done: the
 * Editor pipe is single-instance, and a held connection starves other clients. */
export async function openSession(
  transport: Transport,
  target: ConnectionTarget,
  options: OpenSessionOptions = {},
): Promise<Session> {
  const connection = await dial(transport, target, options.signal)
  return {
    async send(req, sendOptions = {}) {
      try {
        const stamp: SentStamp = { sentAt: undefined }
        return await exchange(transport, connection, req, sendOptions, stamp)
      } catch (error) {
        connection.close()
        throw error
      }
    },
    close: () => connection.close(),
  }
}

/** An established connection plus the framing state shared by its requests. */
interface Connection {
  reader: FrameReader
  isOpen(): boolean
  close(): void
}

async function dial(transport: Transport, target: ConnectionTarget, signal?: AbortSignal): Promise<Connection> {
  if (signal?.aborted) throw new UnityUseError('cli', `cannot connect ${describe(target)}: cancelled`)
  try {
    await transport.connect(target)
  } catch (error) {
    throw new UnityUseError('connection', `cannot connect ${describe(target)}: ${message(error)}`)
  }
  if (signal?.aborted) {
    transport.close()
    throw new UnityUseError('cli', `cannot connect ${describe(target)}: cancelled`)
  }
  let open = true
  return {
    reader: new FrameReader(),
    isOpen: () => open,
    close: () => {
      if (!open) return
      open = false
      transport.close()
    },
  }
}

/** One request → one frame on an established connection. */
async function exchange(
  transport: Transport,
  connection: Connection,
  req: CommandRequest,
  options: SessionSendOptions,
  stamp: SentStamp,
): Promise<RawCommandResponse> {
  const details = (): WireFailureDetails => ({ requestId: req.id, sentAt: stamp.sentAt })
  const failFast = new FailFast<RawCommandResponse>()

  const timer = options.timeoutMs === undefined ? undefined : setTimeout(
    () => failFast.reject(new UnityUseError('timeout', `${req.command} timed out after ${options.timeoutMs}ms`, undefined, details())),
    options.timeoutMs,
  )
  const onAbort = () => failFast.reject(new UnityUseError('cli', `${req.command} cancelled`, undefined, details()))
  options.signal?.addEventListener('abort', onAbort, { once: true })

  const roundTrip = (async (): Promise<RawCommandResponse> => {
    try {
      if (!connection.isOpen()) throw new Error('the connection is closed')
      const sentAt = localRoundTrip()
      stamp.sentAt = sentAt
      await transport.write(encodeFrame(JSON.stringify(req)))
      for (;;) {
        const chunk = await transport.read()
        if (chunk === undefined) {
          throw new UnityUseError('connection', `connection closed before ${req.command} answered`, undefined, details())
        }
        for (const json of connection.reader.push(chunk)) {
          const response = parseResponse(json)
          if (response === undefined) {
            // Legacy {"Error": "..."} frames (handler exception / unknown command /
            // oversized response) carry no id — synthesize one from the request.
            const legacy = legacyErrorMessage(json)
            if (legacy !== undefined) {
              const failed: CommandResponse = { id: req.id, success: false, error: { code: 'HANDLER_ERROR', message: legacy } }
              return { json, response: failed, request: req, sentAt }
            }
            throw new UnityUseError('protocol', `unparseable frame from Unity: ${json.slice(0, 120)}`, undefined, details())
          }
          if (response.id !== req.id) {
            // One-command connections must never see a foreign id: framing is broken.
            throw new UnityUseError('protocol', `response id ${response.id} does not match request ${req.id}`, undefined, details())
          }
          return { json, response, request: req, sentAt }
        }
      }
    } catch (error) {
      if (error instanceof ProtocolError) throw new UnityUseError('protocol', error.message, undefined, details())
      if (error instanceof UnityUseError) throw error
      throw new UnityUseError('connection', `${req.command} failed: ${message(error)}`, undefined, details())
    }
  })()

  try {
    return await Promise.race([roundTrip, failFast.promise])
  } finally {
    if (timer !== undefined) clearTimeout(timer)
    options.signal?.removeEventListener('abort', onAbort)
  }
}

function describe(target: ConnectionTarget): string {
  return target.kind === 'pipe' ? `pipe ${target.name}` : `tcp ${target.host}:${target.port}`
}

function message(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}
