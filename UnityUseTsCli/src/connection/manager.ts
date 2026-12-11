/** One instance connection and the wire exchange (UnityUseCore's `ConnectionManager`).
 *
 * Connecting is more than opening a socket: it ends with a `ping` that proves the
 * Editor's main loop is actually pumping (a pipe can accept connections while a
 * modal dialog blocks every command), and over TCP it carries the pairing
 * challenge-response when the Player is token-protected.
 *
 * Sending a command is deliberately split in two, because the difference decides
 * whether a retry is safe: a failure BEFORE the request is on the wire means it
 * never ran; a lost or late answer AFTER it means it may have.
 */

import { createHash, randomUUID } from 'node:crypto'
import type { Transport } from '../../../UnityUseTsCore/src/core/client.ts'
import type { ConnectionTarget } from '../../../UnityUseTsCore/src/core/connection.ts'
import { localRoundTrip } from '../../../UnityUseTsCore/src/core/time.ts'
import { NetTransport } from '../../../UnityUseTsCore/src/node/transport.ts'
import type { RunContext } from '../context.ts'
import { logError } from '../logger.ts'
import { listLocalPipes } from './enumerate.ts'
import { ProtocolError, ResponseReceiveError, ResponseTimeoutError, TransientConnectionError, errorText } from './errors.ts'
import { beaconDiscover } from './beacon.ts'
import { baseNameOf } from './pipeName.ts'
import type { AddonInfo, AddonParameter, ConnectResult, PipeInfo, PingResult } from './types.ts'
import { isRemote } from './types.ts'

export const CONNECT_TIMEOUT_MS = 10_000
export const DEFAULT_TIMEOUT_MS = 5_000
export const SCRIPT_EXECUTION_TIMEOUT_MS = 30_000
export const SCREENSHOT_TIMEOUT_MS = 15_000
/** How long a ping has to be answered — on a probe as well as on a connect. */
export const PING_TIMEOUT_MS = 3_000
export const PROBE_TIMEOUT_MS = 3_000
export const PROBE_CONCURRENCY = 4
export const MAX_MESSAGE_SIZE = 256 * 1024
/** The wire protocol version this client speaks (the request and response version slots). */
export const PROTOCOL_VERSION = 1

const WINDOWS_PIPE_PREFIX = '\\\\.\\pipe\\'

/** An established connection to one instance, ready for commands. Close it when
 * done: the Editor's pipe is single-instance, a held connection starves every other client. */
export interface LiveConnection {
  /** The pipe name (named pipe) or the TCP host/port and token this connection can be re-opened with. */
  readonly pipeName: string | null
  readonly tcpHost: string | null
  readonly tcpPort: number | null
  readonly token: string | null
  /**
   * Send one command and wait for its frame.
   *
   * Returns the response JSON, or null when the peer ended the stream without
   * answering. Throws {@link ResponseTimeoutError} / {@link ResponseReceiveError}
   * when the command was sent but the answer did not arrive (never retry those
   * blindly), {@link TransientConnectionError} when it definitely was not sent,
   * {@link ProtocolError} when the framing or the envelope is broken.
   */
  sendCommand(command: string, parameters?: object | string | null, timeoutMs?: number): Promise<string | null>
  close(): void
}

export interface ConnectOutcome {
  readonly result: ConnectResult
  /** null unless result.success — a failed connect leaves nothing open. */
  readonly connection: LiveConnection | null
}

// ── connect ────────────────────────────────────────────────────────────────────

/** Connect to a local Editor pipe and verify it with a ping. `connectBudgetMs`
 * is how long to wait for the pipe to accept the connection (the C# engine's
 * 10 s; a missing or busy pipe is reported at the end of it). */
export async function connectPipe(
  ctx: RunContext,
  pipeName: string,
  includeAddons = false,
  connectBudgetMs: number = CONNECT_TIMEOUT_MS,
): Promise<ConnectOutcome> {
  const actualPipeName = pipeName.startsWith(WINDOWS_PIPE_PREFIX) ? pipeName.slice(WINDOWS_PIPE_PREFIX.length) : pipeName
  const connection = new ManagedConnection({ kind: 'pipe', name: actualPipeName }, actualPipeName, null, null, null, ctx.log.trace, connectBudgetMs)
  try {
    await connection.transport.connect(connection.target)
  } catch (error) {
    return { result: failed(pipeConnectError(pipeName, error)), connection: null }
  }

  try {
    const ping = await pingForConnect(ctx, connection, includeAddons)
    if (ping === null) {
      connection.close()
      // The pipe accepted the connection (a background thread answers those) but
      // the command was never handled: commands go through the main thread, and a
      // main loop that does not turn never answers a ping. Distinct from a domain
      // reload, where the pipe disappears outright — say what it most likely is.
      return {
        result: failed(
          'Unity is not processing commands: the pipe is alive and accepts connections, '
          + 'but the editor main loop is not pumping (modal dialog? synchronous import or '
          + 'long-running main-thread work? process suspended?). Dismiss any modal dialog '
          + 'and check the editor/main-thread state, then retry.',
        ),
        connection: null,
      }
    }
    // BaseNameOf copes with a \\.\pipe\ or /tmp/ prefix, the unity_use_ prefix and the hash suffix
    return { result: succeeded(baseNameOf(pipeName), ping), connection }
  } catch (error) {
    connection.close()
    if (error instanceof ProtocolError) {
      return { result: failed(`Connection failed (pipe ${WINDOWS_PIPE_PREFIX}${pipeName}): ${error.message}`), connection: null }
    }
    return { result: failed(`Connection failed (pipe ${WINDOWS_PIPE_PREFIX}${pipeName}): ${errorText(error)}`), connection: null }
  }
}

/** .NET's pipe connect reports "busy" and "not there" by retrying until its
 * deadline and then throwing OperationCanceledException; the CLI prints that
 * message, so a retry budget spent on those codes is reported the same way. */
function pipeConnectError(pipeName: string, error: unknown): string {
  const where = `Connection failed (pipe ${WINDOWS_PIPE_PREFIX}${pipeName})`
  const code = (error as NodeJS.ErrnoException | null)?.code
  if (code === 'ENOENT' || code === 'EPIPE' || code === 'ETIMEDOUT') return `${where}: The operation was canceled.`
  if (code === 'EACCES' || code === 'EPERM') {
    return (
      `${where}: Access to the path is denied.`
      + ' — if this persists, check the exe\'s NTFS integrity level (icacls <exe>; Low IL blocks pipes created by other processes)'
    )
  }
  return `${where}: ${errorText(error)}`
}

/** Connect to a remote Player over TCP: ping, and the pairing challenge-response
 * when the Player asks for a token. A missing or wrong token is a failure that
 * says what to do — never a silent one. */
export async function connectTcp(
  ctx: RunContext,
  host: string,
  port: number,
  includeAddons = false,
  token: string | null = null,
): Promise<ConnectOutcome> {
  const connection = new ManagedConnection({ kind: 'tcp', host, port }, null, host, port, token, ctx.log.trace)
  try {
    await connection.transport.connect(connection.target)
    const { ping, authError } = await pingWithAuth(connection, includeAddons, token)
    if (authError !== null) {
      connection.close()
      return { result: failed(authError), connection: null }
    }
    if (ping === null) {
      connection.close()
      return { result: failed('Failed to communicate with remote Player'), connection: null }
    }
    return { result: succeeded(`${host}:${port}`, ping), connection }
  } catch (error) {
    connection.close()
    return { result: failed(`TCP connection failed: ${errorText(error)}`), connection: null }
  }
}

/** authError non-null means the challenge could not be completed (no token, or
 * the proof was rejected); ping is then null. */
async function pingWithAuth(
  connection: ManagedConnection,
  includeAddons: boolean,
  token: string | null,
): Promise<{ ping: PingResult | null; authError: string | null }> {
  const ping = pingRequest(includeAddons)
  let response = await sendPing(connection, ping.json)
  if (response !== undefined) validateResponseEnvelope(response, ping.id)

  const nonce = extractAuthNonce(response)
  let pingId = ping.id
  if (nonce !== null) {
    if (token === null || token === '') {
      return {
        ping: null,
        authError:
          `This Player requires a pairing token (AUTH_REQUIRED). Pair with: `
          + `pair ${connection.tcpHost}:${connection.tcpPort} --token <token>  `
          + '(token was set on the Player\'s UnityUseRuntimeServer component)',
      }
    }
    const auth = requestJson('auth', JSON.stringify({ proof: computeProof(hashToken(token), nonce) }))
    const authResponse = await sendPing(connection, auth.json)
    if (authResponse === undefined || !authResponse.includes('"success":true')) {
      return {
        ping: null,
        authError:
          'Pairing rejected (AUTH_FAILED): wrong token for this Player. '
          + 'Re-pair with the token set on the Player\'s UnityUseRuntimeServer component.',
      }
    }
    // Authorized: ping again with a fresh id (the old id's response was consumed by the auth exchange)
    const again = pingRequest(includeAddons)
    pingId = again.id
    response = await sendPing(connection, again.json)
  }
  return { ping: parsePingResponse(response ?? null, pingId), authError: null }
}

/** One exchange of the TCP handshake, each on a 3s deadline. Over TCP a deadline
 * that passes is an error (the C# engine reports the cancellation as such);
 * an EOF is not — it reads as "no answer" further up. */
function sendPing(connection: ManagedConnection, json: string): Promise<string | undefined> {
  return within(sendAndWait(connection, json), PING_TIMEOUT_MS).catch((error: unknown) => {
    if (error instanceof DeadlinePassed) throw new TransientConnectionError('The operation was canceled.')
    throw error
  })
}

function pingRequest(includeAddons: boolean): { id: string; json: string } {
  // include_addons=true makes Unity attach the addon list to the ping (pair uses it)
  return requestJson('ping', includeAddons ? '{"include_addons":true}' : null)
}

/** The ping of a connect: any failure other than a protocol violation is logged
 * and reads as "not answered" (null). It has its own deadline — an Editor whose
 * main loop is blocked accepts the connection and then stays silent for good. */
async function pingForConnect(ctx: RunContext, connection: ManagedConnection, includeAddons: boolean): Promise<PingResult | null> {
  try {
    const ping = pingRequest(includeAddons)
    const response = await within(sendAndWait(connection, ping.json), PING_TIMEOUT_MS)
    return parsePingResponse(response ?? null, ping.id)
  } catch (error) {
    if (error instanceof ProtocolError) throw error
    // Logger.Error(e.ToString()): loud on stderr, the same way for every cause
    logError(ctx, error instanceof DeadlinePassed ? `The ping was not answered within ${PING_TIMEOUT_MS}ms` : errorText(error))
    return null
  }
}

/** A protected server answers an unauthenticated ping with AUTH_REQUIRED and a nonce. */
function extractAuthNonce(response: string | undefined): string | null {
  if (response === undefined || response === '' || !response.includes('AUTH_REQUIRED')) return null
  try {
    const root = JSON.parse(response) as { error?: { code?: unknown }; nonce?: unknown }
    if (root.error?.code === 'AUTH_REQUIRED' && typeof root.nonce === 'string') return root.nonce
  } catch {
    // a malformed frame is not an auth response
  }
  return null
}

/** pairingHashHex = lowercase hex(SHA-256(UTF-8(token))) */
export function hashToken(token: string): string {
  return createHash('sha256').update(token, 'utf-8').digest('hex')
}

/** proof = lowercase hex(SHA-256(UTF-8(pairingHashHex + nonceHex))) — the plain
 * token itself never goes on the wire. */
export function computeProof(pairingHashHex: string, nonceHex: string): string {
  return createHash('sha256').update(pairingHashHex + nonceHex, 'utf-8').digest('hex')
}

function succeeded(projectName: string, ping: PingResult): ConnectResult {
  return {
    success: true,
    projectName,
    unityVersion: ping.unityVersion,
    renderPipeline: ping.renderPipeline,
    currentScene: ping.currentScene,
    isPlaying: ping.isPlaying,
    runInBackground: ping.runInBackground,
    editorInteractionMode: ping.editorInteractionMode,
    packageIsLink: ping.packageIsLink,
    packagePath: ping.packagePath,
    projectPath: ping.projectPath,
    isEditor: ping.isEditor,
    addons: ping.addons,
    error: null,
  }
}

function failed(error: string): ConnectResult {
  return {
    success: false,
    projectName: null,
    unityVersion: null,
    renderPipeline: null,
    currentScene: null,
    isPlaying: false,
    runInBackground: false,
    editorInteractionMode: null,
    packageIsLink: null,
    packagePath: null,
    projectPath: null,
    isEditor: true,
    addons: null,
    error,
  }
}

// ── the exchange ───────────────────────────────────────────────────────────────

class ManagedConnection implements LiveConnection {
  readonly target: ConnectionTarget
  readonly pipeName: string | null
  readonly tcpHost: string | null
  readonly tcpPort: number | null
  readonly token: string | null
  readonly transport: Transport
  private readonly frames = new FrameBuffer()
  private closed = false

  constructor(
    target: ConnectionTarget,
    pipeName: string | null,
    tcpHost: string | null,
    tcpPort: number | null,
    token: string | null,
    trace: (line: string) => void,
    connectBudgetMs: number = CONNECT_TIMEOUT_MS,
  ) {
    this.target = target
    this.pipeName = pipeName
    this.tcpHost = tcpHost
    this.tcpPort = tcpPort
    this.token = token
    this.transport = new NetTransport({ trace, connectRetryBudgetMs: connectBudgetMs })
  }

  close(): void {
    if (this.closed) return
    this.closed = true
    this.transport.close()
  }

  async sendCommand(command: string, parameters: object | string | null = null, timeoutMs: number = DEFAULT_TIMEOUT_MS): Promise<string | null> {
    if (this.closed) throw new TransientConnectionError('Connection to Unity was lost. Reconnect and try again.')
    const request = requestJson(command, typeof parameters === 'string' ? parameters : parameters === null ? null : JSON.stringify(parameters))
    const sentAt = localRoundTrip()
    try {
      await sendFrame(this.transport, request.json)
    } catch (error) {
      if (error instanceof ProtocolError) throw error
      throw new TransientConnectionError(errorText(error))
    }
    let response: string | undefined
    try {
      response = await within(this.readFrame(), timeoutMs)
    } catch (error) {
      if (error instanceof ProtocolError) throw error
      if (error instanceof DeadlinePassed) {
        throw new ResponseTimeoutError(
          `No response from Unity within ${timeoutMs}ms (request id=${request.id}, sent at ${sentAt}). `
          + 'The command WAS sent and may already have been (or still be) executed on the Unity side — do NOT '
          + 'blindly retry side-effecting commands. When it finishes, Unity logs the dead response with this '
          + `request id; await it with await_log --filter "${request.id}" --since "${sentAt}", or `
          + `verify the outcome with get_logs --since "${sentAt}" / re-reading the scene state.`,
        )
      }
      throw new ResponseReceiveError(
        'Connection lost while receiving the response AFTER the command was sent. The command may already '
        + `have executed on the Unity side; do NOT blindly retry it. Underlying I/O error: ${errorText(error)}`,
      )
    }
    // EOF keeps the null meaning; only a frame that actually arrived is matched and checked.
    if (response !== undefined) validateResponseEnvelope(response, request.id)
    return response ?? null
  }

  /** One frame off the wire; undefined when the peer ended the stream. */
  async readFrame(): Promise<string | undefined> {
    if (this.closed) return undefined
    for (;;) {
      const frame = this.frames.take()
      if (frame !== undefined) return frame
      const chunk = await this.transport.read()
      if (chunk === undefined) return undefined
      this.frames.push(chunk)
    }
  }
}

interface CommandRequestJson {
  readonly id: string
  readonly json: string
}

function requestJson(command: string, parametersJson: string | null): CommandRequestJson {
  const id = randomUUID()
  const json = JSON.stringify({ id, command, parameters_json: parametersJson, protocol_version: PROTOCOL_VERSION })
  return { id, json }
}

async function sendAndWait(connection: ManagedConnection, json: string): Promise<string | undefined> {
  await sendFrame(connection.transport, json)
  return connection.readFrame()
}

/** Send one frame. A request over the limit is refused here: sending it would
 * only push the server into its lost-framing handling, and the caller would get
 * no better feedback than this. */
async function sendFrame(transport: Transport, message: string): Promise<void> {
  const body = new TextEncoder().encode(message)
  if (body.byteLength > MAX_MESSAGE_SIZE) {
    throw new ProtocolError(`Request too large (${Math.floor(body.byteLength / 1024)}KB > ${MAX_MESSAGE_SIZE / 1024}KB limit)`)
  }
  const frame = new Uint8Array(4 + body.byteLength)
  new DataView(frame.buffer).setInt32(0, body.byteLength, true)
  frame.set(body, 4)
  await transport.write(frame)
}

/** Received bytes, cut into frames. A length prefix that is negative or over
 * the limit means the framing is lost — refuse, never try to resynchronize. */
class FrameBuffer {
  private pending = new Uint8Array(0)

  push(chunk: Uint8Array): void {
    const merged = new Uint8Array(this.pending.byteLength + chunk.byteLength)
    merged.set(this.pending)
    merged.set(chunk, this.pending.byteLength)
    this.pending = merged
  }

  take(): string | undefined {
    if (this.pending.byteLength < 4) return undefined
    const length = new DataView(this.pending.buffer, this.pending.byteOffset, 4).getInt32(0, true)
    if (length < 0) throw new ProtocolError(`Invalid message length: ${length}`)
    if (length > MAX_MESSAGE_SIZE) {
      throw new ProtocolError(`Response too large (${Math.floor(length / 1024)}KB > ${MAX_MESSAGE_SIZE / 1024}KB limit)`)
    }
    if (this.pending.byteLength < 4 + length) return undefined
    const body = this.pending.subarray(4, 4 + length)
    this.pending = this.pending.subarray(4 + length)
    return new TextDecoder('utf-8').decode(body)
  }
}

/** The envelope gate for a frame that arrived: the id-less legacy
 * `{"Error":"..."}` is Unity's reserved shape and passes as it is; every other
 * frame must answer THIS request and carry a boolean success. */
function validateResponseEnvelope(response: string, expectedId: string): void {
  let root: unknown
  try {
    root = JSON.parse(response)
  } catch {
    throw new ProtocolError('Unity response is not valid JSON')
  }
  if (typeof root !== 'object' || root === null || Array.isArray(root)) {
    throw new ProtocolError('Unity response envelope must be a JSON object')
  }
  const record = root as Record<string, unknown>
  if (!('id' in record) && typeof record['Error'] === 'string') return

  const id = record['id']
  if (typeof id !== 'string') throw new ProtocolError('Unity response envelope is missing a string id')
  if (id !== expectedId) {
    throw new ProtocolError(
      `Unity response id mismatch: expected '${expectedId}', received '${id}'. `
      + 'The response belongs to a different request and will not be delivered.',
    )
  }
  if (typeof record['success'] !== 'boolean') {
    throw new ProtocolError('Unity response envelope is missing a boolean success field')
  }
}

/** A ping frame → its data. null = the frame was not a successful envelope. */
function parsePingResponse(response: string | null, expectedId: string): PingResult | null {
  if (response === null) return null
  validateResponseEnvelope(response, expectedId)

  const wrapper = JSON.parse(response) as { success?: unknown; result?: unknown }
  if (wrapper.success !== true) return null
  const result = wrapper.result
  if (typeof result !== 'object' || result === null || Array.isArray(result)) {
    if (result === undefined || result === null) throw new ProtocolError('Malformed ping response: successful envelope has no result')
    throw new ProtocolError('Malformed ping response: result is not an object')
  }
  const fields = result as Record<string, unknown>
  const ping: PingResult = {
    status: pingString(fields, 'status'),
    timestamp: pingString(fields, 'timestamp'),
    unityVersion: pingString(fields, 'unity_version'),
    renderPipeline: pingString(fields, 'render_pipeline'),
    currentScene: pingString(fields, 'current_scene'),
    isPlaying: pingBoolean(fields, 'is_playing', false),
    runInBackground: pingBoolean(fields, 'run_in_background', false),
    editorInteractionMode: pingString(fields, 'editor_interaction_mode'),
    packageIsLink: pingNullableBoolean(fields, 'package_is_link'),
    packagePath: pingString(fields, 'package_path'),
    projectPath: pingString(fields, 'project_path'),
    isEditor: pingBoolean(fields, 'is_editor', true),
    addons: pingAddons(fields['addons']),
  }
  if (ping.status !== 'ok') {
    throw new ProtocolError(`Ping response id '${expectedId}' carried a non-ping result (status '${ping.status ?? '<null>'}')`)
  }
  return ping
}

function pingString(fields: Record<string, unknown>, key: string): string | null {
  const value = fields[key]
  if (value === undefined || value === null) return null
  if (typeof value === 'string') return value
  throw new ProtocolError(`Malformed ping response: field "${key}" must be a string`)
}

function pingBoolean(fields: Record<string, unknown>, key: string, fallback: boolean): boolean {
  const value = pingNullableBoolean(fields, key)
  return value ?? fallback
}

function pingNullableBoolean(fields: Record<string, unknown>, key: string): boolean | null {
  const value = fields[key]
  if (value === undefined || value === null) return null
  if (typeof value === 'boolean') return value
  throw new ProtocolError(`Malformed ping response: field "${key}" must be a boolean`)
}

/** The addon list as UnityUseCore's AddonInfo model reads it: `path` and `name`
 * default to "", the rest to null, and a field of the wrong shape is a malformed
 * response (the C# model binder rejects it too). */
function pingAddons(value: unknown): AddonInfo[] | null {
  if (value === undefined || value === null) return null
  if (!Array.isArray(value)) throw new ProtocolError('Malformed ping response: field "addons" must be an array')
  return value.map((addon) => parseAddon(addon, 'addons'))
}

function parseAddon(value: unknown, key: string): AddonInfo {
  const record = modelObject(value, key)
  const parameters = record['parameters']
  return {
    path: modelText(record['path'], `${key}.path`),
    name: modelText(record['name'], `${key}.name`),
    description: modelNullableText(record['description'], `${key}.description`),
    category: modelNullableText(record['category'], `${key}.category`),
    parameters:
      parameters === undefined || parameters === null
        ? null
        : modelArray(parameters, `${key}.parameters`).map((parameter, index) => parseAddonParameter(parameter, `${key}.parameters[${index}]`)),
  }
}

function parseAddonParameter(value: unknown, key: string): AddonParameter {
  const record = modelObject(value, key)
  return {
    name: modelText(record['name'], `${key}.name`),
    type: modelText(record['type'], `${key}.type`),
    defaultValue: modelNullableText(record['default_value'], `${key}.default_value`),
    description: modelNullableText(record['description'], `${key}.description`),
  }
}

/** Model binder semantics, one property at a time: absent keeps the property's
 * default, null is allowed where the property is nullable, anything else of the
 * wrong shape is a malformed response. */
function modelObject(value: unknown, key: string): Record<string, unknown> {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    throw new ProtocolError(`Malformed ping response: field "${key}" must be an object`)
  }
  return value as Record<string, unknown>
}

function modelArray(value: unknown, key: string): unknown[] {
  if (!Array.isArray(value)) throw new ProtocolError(`Malformed ping response: field "${key}" must be an array`)
  return value
}

function modelText(value: unknown, key: string): string {
  return value === undefined || value === null ? '' : modelNullableText(value, key) ?? ''
}

function modelNullableText(value: unknown, key: string): string | null {
  if (value === undefined || value === null) return null
  if (typeof value === 'string') return value
  throw new ProtocolError(`Malformed ping response: field "${key}" must be a string`)
}

class DeadlinePassed extends Error {
  constructor() {
    super('deadline passed')
    this.name = 'DeadlinePassed'
  }
}

/** `work`, or a {@link DeadlinePassed} rejection once `ms` has elapsed. */
function within<T>(work: Promise<T>, ms: number): Promise<T> {
  return new Promise<T>((resolve, reject) => {
    const timer = setTimeout(() => reject(new DeadlinePassed()), ms)
    work.then(
      (value) => {
        clearTimeout(timer)
        resolve(value)
      },
      (error: unknown) => {
        clearTimeout(timer)
        reject(error)
      },
    )
  })
}

// ── scan ──────────────────────────────────────────────────────────────────────

/** Local pipes only — zero network, zero waiting. */
export function scanPipes(ctx: RunContext, query: string | null): PipeInfo[] {
  return listLocalPipes(ctx, query)
}

/** Local pipes plus the Players that answered the UDP probe; a local pipe wins
 * when names clash. */
export async function scanPipesWithLan(ctx: RunContext, query: string | null): Promise<PipeInfo[]> {
  const local = scanPipes(ctx, query)
  let remote: PipeInfo[] = []
  try {
    remote = await beaconDiscover(ctx, query)
  } catch {
    // discovery failing must not cost the local result
  }
  const seen = new Set<string>()
  const results: PipeInfo[] = []
  for (const pipe of [...local, ...remote]) {
    if (!seen.has(pipe.name)) {
      seen.add(pipe.name)
      results.push(pipe)
    }
  }
  return results
}

/** Every instance, probed: project path, Unity version, Editor or Player, and
 * whether it answers. A dead socket file shows up as "not responding" instead of
 * looking alive. The query filter runs last — matching on a project path is only
 * possible once the ping has reported it. */
export async function scanPipesEnriched(ctx: RunContext, query: string | null, includeLan: boolean): Promise<PipeInfo[]> {
  const pipes = includeLan ? await scanPipesWithLan(ctx, null) : scanPipes(ctx, null)
  await probePipes(ctx, pipes)
  if (query === null || query === '') return pipes
  const needle = query.toLowerCase()
  return pipes.filter(
    (p) => p.name.toLowerCase().includes(needle) || (p.projectPath !== null && p.projectPath.toLowerCase().includes(needle)),
  )
}

/** Probe every instance, at most {@link PROBE_CONCURRENCY} at a time, each on
 * its own connection with its own deadline. One that fails stays in the list
 * as not responding. */
export async function probePipes(ctx: RunContext, pipes: readonly PipeInfo[], timeoutMs: number = PROBE_TIMEOUT_MS): Promise<void> {
  let next = 0
  const worker = async (): Promise<void> => {
    for (;;) {
      const pipe = pipes[next++]
      if (pipe === undefined) return
      try {
        await probePipe(ctx, pipe, timeoutMs)
      } catch {
        pipe.responding = false
      }
    }
  }
  await Promise.all(Array.from({ length: Math.min(PROBE_CONCURRENCY, pipes.length) }, worker))
}

/** Connect to one instance and ping it, to fill in what enumeration cannot know.
 * Read-only, on its own connection; connect and ping share the one deadline. */
export async function probePipe(ctx: RunContext, pipe: PipeInfo, timeoutMs: number = PROBE_TIMEOUT_MS): Promise<void> {
  pipe.responding = false
  const remote = isRemote(pipe)
  const target: ConnectionTarget = remote
    ? { kind: 'tcp', host: pipe.host!, port: pipe.port! }
    : { kind: 'pipe', name: pipe.name.startsWith(WINDOWS_PIPE_PREFIX) ? pipe.name.slice(WINDOWS_PIPE_PREFIX.length) : pipe.name }
  const connection = new ManagedConnection(target, null, null, null, null, ctx.log.trace, timeoutMs)
  try {
    const ping = pingRequest(false)
    const response = await within(
      (async () => {
        await connection.transport.connect(target)
        return sendAndWait(connection, ping.json)
      })(),
      timeoutMs,
    )
    if (response === undefined) return
    validateResponseEnvelope(response, ping.id)
    // A protected Player answers an unauthenticated ping with AUTH_REQUIRED + nonce:
    // an answer is life; the metadata stays what the beacon announced.
    if (remote && extractAuthNonce(response) !== null) {
      pipe.responding = true
      return
    }
    const parsed = parsePingResponse(response, ping.id)
    if (parsed === null) return
    pipe.responding = true
    pipe.projectPath = parsed.projectPath
    pipe.unityVersion = parsed.unityVersion
    pipe.isEditor = parsed.isEditor
  } finally {
    connection.close()
  }
}
