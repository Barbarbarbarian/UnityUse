/** `await_log` — block until a Console log line matches, or time out.
 *
 * The consuming end of the async commands' contract (run_tests / refresh_assets /
 * play_mode answer with a task stub; the result lands as a "task finished" marker):
 * instead of a hand-rolled "sleep N; get_logs" loop, one call waits.
 *
 *   --since <stub timestamp>   race-free anchor: a fast task finishes within one
 *                              agent turn, so the marker may already be in the log
 *   (no --since)               wait for the NEXT match: the newest existing match
 *                              at the first poll is the floor — no clock involved
 *
 * Exit codes: 0 matched, 5 timed out (retryable), 3 connection lost.
 *
 * Polling opens a fresh connection for every round and closes it right after: a
 * single-instance pipe is free for other clients in between, and a domain reload
 * only costs one round. The target is the instance the first connection resolved
 * to — it is not resolved again, so auto-pair cannot silently move the wait to
 * another instance. */

import { randomUUID } from 'node:crypto'
import { getFlag, parseIntFlag, parseFlags } from '../args.ts'
import { exitWithCurrentCode, writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { getConnected } from '../connection/autoConnect.ts'
import { connectPipe, connectTcp } from '../connection/manager.ts'
import type { LiveConnection } from '../connection/manager.ts'
import { formatDouble, formatFixed, roundBankers } from '../dotnetNumber.ts'
import { tryParseTimestamp } from '../dotnetText.ts'
import { stringProperty, writeValueDefaultEncoded } from '../envelope.ts'
import { EXIT_SUCCESS } from '../exitCodes.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import { logDebug } from '../logger.ts'
import type { UnityCommand } from './index.ts'
import { isFilled } from './shared.ts'

const POLL_DELAY_MS = 500
/** Lines one poll asks for; matches beyond that are not seen. */
const POLL_COUNT = 100

export const awaitLogCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, { known: ['--filter', '--since', '--level', '--exclude', '--timeout', '--count'], ignoreCase: true })
    if (parsed === undefined) return

    const filter = getFlag(parsed, '--filter') ?? null
    if (!isFilled(filter)) {
      writeError(ctx, 'await_log requires --filter (the marker pattern). Without a pattern any log line would match.')
      return
    }

    const since = getFlag(parsed, '--since') ?? null
    if (isFilled(since) && tryParseTimestamp(since) === null) {
      writeError(ctx, `Invalid --since timestamp: '${since}' (expected ISO 8601, e.g. the envelope timestamp of any prior response)`)
      return
    }

    const timeout = parseIntFlag(ctx, getFlag(parsed, '--timeout'), '--timeout', 60)
    if (!timeout.ok) return
    if (timeout.value < 1 || timeout.value > 600) {
      writeError(
        ctx,
        `--timeout expects seconds 1-600, got ${timeout.value}. Longer waits belong to host-side scheduling; `
        + 'the exit code on timeout is 5 (retryable), so chained short waits are the resilient pattern.',
      )
      return
    }

    const count = parseIntFlag(ctx, getFlag(parsed, '--count'), '--count', 5)
    if (!count.ok) return

    const level = getFlag(parsed, '--level') ?? 'all'
    const exclude = getFlag(parsed, '--exclude') ?? null

    await awaitLog(ctx, filter, since, level, exclude, timeout.value, count.value)
  },
}

async function awaitLog(
  ctx: RunContext,
  filter: string,
  since: string | null,
  level: string,
  exclude: string | null,
  timeoutSec: number,
  count: number,
): Promise<void> {
  const startedAt = Date.now()
  const deadline = startedAt + timeoutSec * 1000

  // Resolve the target (saved pairing or auto-pair). A failure here does not end
  // the command: await_log typically runs right after refresh_assets, and landing
  // in the import / compile / domain-reload window — the pipe is alive but the
  // main loop is not pumping — is the normal case, not an exception. The loop
  // retries the same state every round, so the first connection has no reason to
  // be treated differently. Only when nothing resolves before the deadline is this
  // a timeout (exit 5, retryable); each attempt's own reason was printed by the
  // connection layer.
  let target: LiveConnection | null = null
  let resolutionNoted = false
  for (;;) {
    const first = await getConnected(ctx)
    if (first !== null) {
      target = first.connection
      first.connection.close()
      break
    }
    if (Date.now() >= deadline) {
      writeError(
        ctx,
        `await_log could not resolve a Unity instance within ${timeoutSec}s `
          + '(reloading, closed, or main loop stalled; per-attempt reasons above). '
          + 'Exit 5 = retryable: re-run as-is once the editor responds.',
        'timeout',
      )
      return
    }
    if (!resolutionNoted) {
      ctx.err('(await_log: instance resolution failed — retrying until the deadline; per-attempt reasons above)')
      resolutionNoted = true
    }
    await delay(POLL_DELAY_MS)
  }
  const pipeName = target.pipeName
  const tcpHost = target.tcpHost
  const tcpPort = target.tcpPort
  const token = target.token
  if (pipeName === null && (tcpHost === null || tcpPort === null)) {
    writeError(ctx, 'Connected, but the instance did not expose a reconnect target', 'connection')
    exitWithCurrentCode(ctx)
  }

  // Without --since the floor is the newest match of the first successful poll ("wait for the next one")
  let nextOccurrenceFloor: bigint | null = null
  let firstPoll = !isFilled(since)
  let polls = 0
  let connectedPolls = 0

  for (;;) {
    polls++
    const pollStartedAt = Date.now()
    let response: string | null = null
    try {
      const opened = pipeName !== null ? await connectPipe(ctx, pipeName) : await connectTcp(ctx, tcpHost!, tcpPort!, false, token)
      const poll = opened.connection
      if (opened.result.success && poll !== null) {
        connectedPolls++
        response = await poll.sendCommand('get_logs', { count: POLL_COUNT, level, filter, exclude, since })
      } else {
        logDebug(ctx, `[await_log] poll ${polls}: connect failed — ${opened.result.error}`)
      }
      poll?.close()
    } catch (error) {
      // The reload / disconnect window: the next round tries again, the deadline is the backstop
      logDebug(ctx, `[await_log] poll ${polls}: attempt threw after ${Date.now() - pollStartedAt}ms — ${describe(error)}`)
    }

    let matchedCount = 0
    if (response !== null) {
      const found = extractMatches(response, firstPoll, nextOccurrenceFloor, count)
      firstPoll = false
      matchedCount = found.matched.length
      if (found.matched.length > 0) {
        // A match is success: the connection failures inside the first-connect / poll window went
        // through writeError and left a typed exit code behind (landing in the reload window when
        // entering Play mode is the normal case). Without the reset, stdout carries the success
        // document while the process exits 3 (connection lost, retryable) — a caller that branches
        // on the exit code retries a wait that succeeded.
        ctx.exitCode = EXIT_SUCCESS
        printMatched(ctx, found.matched, Date.now() - startedAt, since, nextOccurrenceFloor)
        return
      }
      nextOccurrenceFloor = found.floor
    }
    logDebug(
      ctx,
      `[await_log] poll ${polls}: connect+query ${Date.now() - pollStartedAt}ms, `
        + `resp=${response === null ? 'null' : String(response.length)}, matched=${matchedCount}, `
        + `total ${formatFixed((Date.now() - startedAt) / 1000, 1)}s`,
    )

    if (Date.now() >= deadline) {
      const reachability = connectedPolls === 0
        ? ' The editor was unreachable for the entire window (reloading, closed, or main loop stalled).'
        : ''
      writeError(
        ctx,
        `await_log timed out after ${timeoutSec}s waiting for /${filter}/`
          + `${since !== null ? ` since ${since}` : ' (next occurrence)'}`
          + `.${reachability} Exit 5 = retryable: re-run as-is, or pass the earlier response's envelope timestamp via --since.`,
        'timeout',
      )
      return
    }
    await delay(POLL_DELAY_MS)
  }
}

interface Matches {
  readonly matched: readonly JsonElement[]
  readonly floor: bigint | null
}

/** The matching entries of one get_logs answer, and the floor to carry forward.
 * With `floorPoll` only the floor is recorded (the newest existing match): the
 * first poll of the default mode, which waits for the NEXT occurrence. */
function extractMatches(frame: string, floorPoll: boolean, currentFloor: bigint | null, count: number): Matches {
  const matched: JsonElement[] = []
  let newFloor = currentFloor
  try {
    const logs = JsonElement.parse(frame).get('result').get('logs')
    if (logs.kind !== 'array') return { matched, floor: newFloor }

    for (const entry of logs.items()) {
      const timestampText = stringProperty(entry, 'timestamp')
      if (timestampText === null) continue
      const timestamp = tryParseTimestamp(timestampText)
      if (timestamp === null) continue

      if (floorPoll) {
        if (newFloor === null || timestamp > newFloor) newFloor = timestamp
        continue
      }
      if (currentFloor !== null && timestamp <= currentFloor) continue

      matched.push(entry)
      if (matched.length >= count) break
    }
  } catch (error) {
    // A garbled answer is left to the next round or the timeout (a lasting one is disclosed by those)
    if (!(error instanceof JsonSyntaxError)) throw error
  }
  return { matched, floor: newFloor }
}

function printMatched(ctx: RunContext, matched: readonly JsonElement[], waitedMs: number, since: string | null, floor: bigint | null): void {
  if (ctx.jsonMode) {
    // A document of get_logs' shape, so stdout stays one parseable JSON value. The
    // entries go through a writer with the default encoder: numbers as Unity wrote
    // them, strings escaped again (a `+` comes out as \u002B)
    ctx.out(
      `{"id":"${randomUUID()}","success":true,"result":{"logs":[${matched.map((entry) => writeValueDefaultEncoded(entry)).join(',')}],`
      + `"count":${matched.length},"waited_ms":${formatDouble(roundBankers(waitedMs))}}}`,
    )
    return
  }

  for (const entry of matched) {
    ctx.out(`${stringProperty(entry, 'timestamp') ?? '?'} [${stringProperty(entry, 'level') ?? '?'}] ${stringProperty(entry, 'message') ?? ''}`)
  }
  ctx.out(
    `\nMatched ${matched.length} ${matched.length === 1 ? 'entry' : 'entries'} after waiting ${formatFixed(waitedMs / 1000, 1)}s`
      + `${since !== null ? ` (since ${since})` : floor !== null ? ' (next occurrence)' : ''}`,
  )
}

function describe(error: unknown): string {
  return error instanceof Error ? `${error.name}: ${error.message}` : String(error)
}

function delay(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms))
}
