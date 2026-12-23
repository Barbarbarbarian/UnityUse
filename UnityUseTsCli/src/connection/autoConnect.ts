/** Getting a connected instance for a command, and running the command on it
 * (UnityCommandBase's `GetConnectedAsync` / `ExecuteWithConnectionAsync`).
 *
 * Which instance a command talks to, in order:
 *
 *   1. the saved connection (`.unityuse/connection`) — while its pipe is live.
 *      It gets a grace window for a domain reload and can re-point itself when
 *      the same project's pipe was renamed; it is NEVER silently swapped for
 *      another project
 *   2. auto-pair, only once the saved connection is truly unusable — and then
 *      the bypass is announced, with the reason
 *   3. the working directory only breaks a tie afterwards; it never jumps the queue
 *
 * A domain reload (compile, enter/leave Play mode) drops the pipe for a moment,
 * so the first command sent right after one often fails. Connect failures are
 * retried a few times; a command that was SENT is never re-sent on a mere I/O
 * error — nobody knows whether Unity already ran it.
 */

import { ExitNow, writeError } from '../context.ts'
import { exitWithCurrentCode } from '../context.ts'
import type { RunContext } from '../context.ts'
import { isTcp, saveConnection, tryLoadConnection } from './config.ts'
import type { ConnectionConfig } from './config.ts'
import { ProtocolError, ResponseReceiveError, ResponseTimeoutError, TransientConnectionError, errorText } from './errors.ts'
import { connectPipe, connectTcp } from './manager.ts'
import type { ConnectOutcome, LiveConnection } from './manager.ts'
import { scanPipes, scanPipesEnriched } from './manager.ts'
import { formatCandidates, resolvePairTarget, reresolveConfig } from './pairing.ts'
import { samePath } from './pipeName.ts'
import { isUnityRunning, noInstancesMessage } from './unityPresence.ts'
import type { ConnectResult, PipeInfo } from './types.ts'
import { isRemote } from './types.ts'

/** How long a saved pairing's pipe may be missing before it is given up on
 * (a script compilation takes a few seconds; a long import longer). */
export const SAVED_CONNECTION_GRACE_MS = 20_000
const GRACE_POLL_MS = 500
const RECONNECT_ATTEMPTS = 2
const RECONNECT_WAIT_MS = 3_000
const TRANSIENT_RETRY_WAIT_MS = 3_000

/** The waits of {@link getConnected} (the C# engine's values by default), plus
 * two seams for tests: what discovery sees can be scripted, so the "only one
 * instance" and "ambiguous" decisions can be exercised on a machine that has
 * real Editors running. */
export interface ConnectOptions {
  readonly graceMs?: number
  readonly reconnectWaitMs?: number
  readonly transientRetryWaitMs?: number
  /** Replaces the enriched scan (the instance list with project paths). */
  readonly discover?: (ctx: RunContext, includeLan: boolean) => Promise<PipeInfo[]>
  /** Replaces the local listing without probing. */
  readonly listLocal?: (ctx: RunContext, query: string | null) => PipeInfo[]
}

export interface ConnectedInstance {
  readonly connection: LiveConnection
  readonly result: ConnectResult
  /** True when this command picked the instance itself (not from a saved pairing). */
  readonly autoConnect: boolean
}

export async function getConnected(ctx: RunContext, options: ConnectOptions = {}): Promise<ConnectedInstance | null> {
  const graceMs = options.graceMs ?? SAVED_CONNECTION_GRACE_MS
  const reconnectWaitMs = options.reconnectWaitMs ?? RECONNECT_WAIT_MS
  const discover = options.discover ?? ((context: RunContext, includeLan: boolean) => scanPipesEnriched(context, null, includeLan))
  const listLocal = options.listLocal ?? ((context: RunContext, query: string | null) => scanPipes(context, query))

  let savedBypass: string | null = null
  const { config, problem } = tryLoadConnection(ctx)
  if (problem !== null) {
    // The file is there but unusable (half-written JSON, a hand-made bad escape):
    // say so and go on to auto-pair — the ambiguity error below carries the reason
    savedBypass = problem
    ctx.err(`(saved connection UNREADABLE: ${problem}; falling back to auto-pairing)`)
  }

  // A saved TCP connection
  if (config !== null && isTcp(config)) {
    const outcome = await connectTcp(ctx, config.host!, config.port!, false, config.token)
    if (outcome.result.success) return connected(outcome, false)
    writeError(ctx, `TCP connection failed: ${outcome.result.error}`, 'connection')
    return null
  }

  // A saved pipe connection, or discovery
  let pipeName: string | null = null
  let autoConnect = false

  if (config !== null && config.name !== '' && !isTcp(config)) {
    // refresh_assets triggers a recompile and the pipe vanishes for a moment:
    // poll a while instead of failing. And never drift to another project — an
    // editor that "reconnected" agents to the wrong instance had scripts run there.
    const started = Date.now()
    let available: PipeInfo[] = []
    let firstPoll = true
    for (;;) {
      // The first poll is the enriched scan: re-pointing by project_path needs it
      available = firstPoll ? await discover(ctx, false) : listLocal(ctx, null)
      firstPoll = false

      if (available.some((p) => p.name === config.name)) {
        pipeName = config.name
        break
      }

      // Self-healing: the configured name is gone but the same project is live
      // under its new name (a rename migration / a moved project). Announced loudly.
      const healed = reresolveConfig(config, available, ctx.cwd)
      if (healed !== null) {
        saveConnection(ctx, healed)
        ctx.err(`(re-paired by project path: '${config.name}' -> '${healed.name}'${healed.projectPath !== null ? ` — ${healed.projectPath}` : ''})`)
        pipeName = healed.name
        break
      }

      if (Date.now() - started >= graceMs) break
      await delay(GRACE_POLL_MS)
    }

    if (pipeName === null) {
      // The saved pairing is unusable after the grace window and self-healing:
      // fall through to auto-pair (the working-directory rule applies as usual)
      // and say exactly why it was bypassed.
      const projectLive = config.projectPath !== null
        && available.some((p) => p.projectPath !== null && samePath(ctx.cwd, p.projectPath, config.projectPath!))
      savedBypass = config.projectPath !== null && !projectLive
        ? `saved connection '${config.name}' points at project '${config.projectPath}' which is not live (closed or moved)`
        : `saved connection '${config.name}' did not match any live instance after the 20s grace window (reload longer than usual / not responding)`
      ctx.err(`(${savedBypass}; falling back to auto-pairing — run 'pair <project-path-or-pipe-name>' to switch permanently)`)
    }
  }

  if (pipeName === null) {
    // Discovery (no saved pairing, or the saved one bypassed just above). Enriched:
    // auto-pair needs project_path both to break ties with the working directory
    // and to store as the saved pairing's anchor. Local pipes only by default —
    // nothing is sent to the LAN (a remote Player takes pair <host>:port or scan --include-lan).
    const probed = await discover(ctx, false)

    // A lone remote instance keeps the "only one → connect" meaning
    if (probed.length === 1 && isRemote(probed[0]!)) {
      const only = probed[0]!
      // The token cannot be known here: a protected Player answers with guidance (pair --token)
      const outcome = await connectTcp(ctx, only.host!, only.port!, false, null)
      if (outcome.result.success) {
        reportConfigDirCreated(ctx, saveConnection(ctx, tcpConfig(`${only.host}:${only.port}`, only.host!, only.port!, null, outcome.result.projectPath)))
        return connected(outcome, false)
      }
      writeError(ctx, `Connection failed: ${outcome.result.error}`, 'connection')
      return null
    }

    const target = resolvePairTarget(ctx.cwd, null, probed)
    switch (target.kind) {
      case 'single':
      case 'cwd-unique': {
        const pipe = target.pipe!
        pipeName = pipe.name
        autoConnect = true
        // Announced loudly: a wrong target is visible on the very first command
        ctx.err(
          `Auto-connecting to: ${pipe.projectName} (${pipe.projectPath ?? pipe.name})`
          + (probed.length > 1 ? ` — ${probed.length - 1} other instance(s) live; use 'pair <project-path-or-pipe-name>' to switch` : '')
          + (savedBypass !== null ? ` — replacing the unavailable saved pairing${config !== null ? ` ('${config.name}')` : ''}` : ''),
        )
        reportConfigDirCreated(ctx, saveConnection(ctx, pipeConfig(pipe)))
        break
      }
      case 'ambiguous':
        // Arrived here from a bypassed saved pairing? One error says both things —
        // why it was bypassed and why auto-pair cannot decide — so nobody needs three rounds of diagnosis
        writeError(
          ctx,
          `${savedBypass !== null ? `${savedBypass}; auto-pairing found ` : 'Multiple Unity instances found '}`
          + `${probed.length} instances and the working directory does not uniquely identify one. `
          + `Specify one: pair <project-path-or-pipe-name>\n${formatCandidates(target.candidates)}`,
          'connection',
        )
        return null
      default:
        // NU-190 triage: editor running with zero pipes -> point at the package
        // install ('pair' would fail identically here); editor off -> old text
        writeError(
          ctx,
          `${savedBypass !== null ? `${savedBypass}; and no other local instance is live. ` : ''}`
          + (isUnityRunning(ctx)
            ? noInstancesMessage(true)
            : "No local Unity instances found. Run 'pair' command first."),
          'connection',
        )
        return null
    }
  }

  // Connect + ping, retried a few times: inside a domain-reload window the pipe
  // can be "there but the handshake is cut short" (most common for the first
  // command after a refresh_assets). Only while the paired pipe is still alive —
  // alive means the Editor is coming back; gone is the grace loop's business.
  let outcome: ConnectOutcome = await connectPipe(ctx, pipeName)
  for (let attempt = 0; !outcome.result.success; attempt++) {
    const pipeStillExists = listLocal(ctx, null).some((p) => p.name === pipeName)
    if (attempt >= RECONNECT_ATTEMPTS || !pipeStillExists) {
      writeError(ctx, `Connection failed: ${outcome.result.error}`, 'connection')
      return null
    }
    ctx.err(`(connection attempt ${attempt + 1} failed during reload window; retrying...)`)
    await delay(reconnectWaitMs)
    outcome = await connectPipe(ctx, pipeName)
  }

  if (autoConnect) printConnectionInfo(ctx, outcome.result)
  return connected(outcome, autoConnect)
}

/** A successful connect always hands back its live connection. */
function connected(outcome: ConnectOutcome, autoConnect: boolean): ConnectedInstance {
  if (outcome.connection === null) throw new Error('a successful connect must hand back its connection')
  return { connection: outcome.connection, result: outcome.result, autoConnect }
}

/** Run `action` on a connected instance. Any failure is reported and the run
 * ends right there with the typed exit code. */
export async function runWithConnection(
  ctx: RunContext,
  action: (connection: LiveConnection) => Promise<void>,
  options: ConnectOptions = {},
): Promise<void> {
  if ((await attemptWithConnection(ctx, action, options)) === FAILED) exitWithCurrentCode(ctx)
}

/** Like {@link runWithConnection}, but a reported failure does not end the run:
 * `action` is simply skipped and `fallback` is its result. */
export async function runWithConnectionValue<T>(
  ctx: RunContext,
  action: (connection: LiveConnection) => Promise<T>,
  fallback: T,
  options: ConnectOptions = {},
): Promise<T> {
  const result = await attemptWithConnection(ctx, action, options)
  return result === FAILED ? fallback : result
}

const FAILED: unique symbol = Symbol('reported')

async function attemptWithConnection<T>(
  ctx: RunContext,
  action: (connection: LiveConnection) => Promise<T>,
  options: ConnectOptions,
): Promise<T | typeof FAILED> {
  for (let attempt = 0; ; attempt++) {
    const connected = await getConnected(ctx, options)
    if (connected === null) return FAILED
    const { connection } = connected
    try {
      return await action(connection)
    } catch (error) {
      // A command that ended the run from inside (Environment.Exit in the C# engine) is not a failure of the connection
      if (error instanceof ExitNow) throw error
      // A failure while receiving happened after the command was delivered: never retried
      if (error instanceof ResponseReceiveError) {
        writeError(ctx, error.message, 'connection')
        return FAILED
      }
      // The command went out and no answer came: it may already have run — a retry would double the side effect
      if (error instanceof ResponseTimeoutError) {
        writeError(ctx, error.message, 'timeout')
        return FAILED
      }
      if (error instanceof ProtocolError) {
        writeError(ctx, error.message, 'protocol')
        return FAILED
      }
      if (attempt < 1 && error instanceof TransientConnectionError) {
        // Only a connection/transport hiccup from before the command was sent is retried, once
        connection.close()
        ctx.err(`(transient pipe error: ${error.name}; waiting for Unity to recover and retrying once...)`)
        await delay(options.transientRetryWaitMs ?? TRANSIENT_RETRY_WAIT_MS)
        continue
      }
      if (error instanceof TransientConnectionError) {
        // Still failing after the retry: say whether the Editor is blocked or reloading
        writeError(ctx, formatUnresponsiveError(ctx, error, listLocalOf(options)), 'connection')
        return FAILED
      }
      // Anything else that escaped is still wrapped into a failure envelope — the --json stdout stays one document
      writeError(ctx, errorText(error), 'connection')
      return FAILED
    } finally {
      connection.close()
    }
  }
}

/** Connection context is chit-chat: stderr, never mixed into the command data. */
function printConnectionInfo(ctx: RunContext, result: ConnectResult): void {
  if (result.unityVersion !== null && result.unityVersion !== '') ctx.err(`Unity version: ${result.unityVersion}`)
  if (result.renderPipeline !== null && result.renderPipeline !== '') ctx.err(`Render pipeline: ${result.renderPipeline}`)
  if (result.currentScene !== null && result.currentScene !== '') ctx.err(`Current scene: ${result.currentScene}`)
  if (result.isPlaying) ctx.err('Play mode: Playing')
}

/** After a retry still fails: is the pipe alive (Unity not processing — a modal
 * dialog, a synchronous import, a hung main thread) or gone (a domain reload,
 * the project closed)? The two need opposite reactions, so tell the agent which. */
function formatUnresponsiveError(ctx: RunContext, error: Error, listLocal: (ctx: RunContext, query: string | null) => PipeInfo[]): string {
  let pipeAlive = false
  const { config } = tryLoadConnection(ctx)
  const pairedName = config !== null && !isTcp(config) ? config.name : null
  if (pairedName !== null && pairedName !== '') {
    try {
      pipeAlive = listLocal(ctx, null).some((p) => p.name === pairedName)
    } catch {
      // a failed probe must not get in the way of the message
    }
  }
  const state = pipeAlive
    ? 'the pipe is alive but Unity is not processing commands (main loop blocked — '
      + 'likely a modal dialog, synchronous import/long main-thread work, or a suspended editor process)'
    : 'the Unity listener is gone (domain reload in progress, or the project was closed)'
  return `Unity is not responding (${error.name}: ${error.message}). Based on pipe state, ${state}.\n`
    + 'Dismiss any modal dialog and check the editor/main-thread state before retrying. Pairing is kept.'
}

/** After saving a pairing, echo "directory created" with the full path: the
 * `.unityuse` directory follows the process working directory, and once a shell
 * drifts with `cd` the config silently lands in the wrong place. Text mode goes
 * to stdout; --json mode to stderr (stdout is reserved for the one JSON document). */
export function reportConfigDirCreated(ctx: RunContext, dirCreatedNote: string | null): void {
  if (dirCreatedNote === null) return
  if (ctx.jsonMode) ctx.err(dirCreatedNote)
  else ctx.out(dirCreatedNote)
}

function listLocalOf(options: ConnectOptions): (ctx: RunContext, query: string | null) => PipeInfo[] {
  return options.listLocal ?? ((context: RunContext, query: string | null) => scanPipes(context, query))
}

function pipeConfig(pipe: PipeInfo): ConnectionConfig {
  return { name: pipe.name, host: null, port: null, token: null, projectPath: pipe.projectPath }
}

function tcpConfig(name: string, host: string, port: number, token: string | null, projectPath: string | null): ConnectionConfig {
  return { name, host, port, token, projectPath }
}

function delay(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms))
}
