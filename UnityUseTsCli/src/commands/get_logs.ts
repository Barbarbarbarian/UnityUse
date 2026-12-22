/** `get_logs` (alias `logs`) — what Unity's Console holds. */

import { getFlag, parseIntFlag, parseFlags } from '../args.ts'
import { ExitNow, writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { detectResponseFailure, emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { dotnetTrim } from '../dotnetText.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { boolProperty, intProperty, isFilled, sendToUnity } from './shared.ts'

export const getLogsCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, { known: ['--count', '--level', '--filter', '--exclude', '--since'], ignoreCase: true })
    if (parsed === undefined) return

    const count = parseIntFlag(ctx, getFlag(parsed, '--count'), '--count', 50)
    if (!count.ok) return
    let level = 'all'
    const levelText = getFlag(parsed, '--level')
    if (isFilled(levelText)) level = levelText
    const filter = getFlag(parsed, '--filter') ?? null
    const since = getFlag(parsed, '--since') ?? null
    const exclude = getFlag(parsed, '--exclude') ?? null

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(ctx, connection, 'get_logs', {
        count: count.value,
        level,
        filter,
        exclude,
        since,
      })
      if (response === null) return
      printLogs(ctx, response)
    })
  },
}

function printLogs(ctx: RunContext, frame: string): void {
  if (emitRawJson(ctx, frame)) return
  if (processResponse(ctx, frame)) return

  try {
    const root = JsonElement.parse(frame)
    // A Unity-side refusal (a bad --filter regex, a refused run) must bubble in text
    // mode the way --json normalizes it: the same three-shape detection decides in
    // both modes — "Logs (0 entries):" with exit 0 would disagree with --json on the
    // very same response.
    const failure = detectResponseFailure(root)
    if (failure !== null) {
      writeError(ctx, failure.message, failure.type)
      return
    }
    const result = root.get('result')
    const logs = result.kind === 'object' ? result.get('logs') : JsonElement.UNDEFINED
    if (logs.kind !== 'array') {
      ctx.out(root.toString())
      return
    }

    const list = logs.items()
    // total_matches is everything in the buffer that passes the filters; truncated
    // means matches were left out — narrow with --since / --filter, or accept it
    const totalMatches = intProperty(result, 'total_matches')
    const truncated = boolProperty(result, 'truncated')
    let header = truncated
      ? `Logs (${list.length} of ${totalMatches} matching entries — buffer has more; narrow with --since/--filter):`
      : `Logs (${list.length} entries):`

    // One call returns at most 500: a larger --count is cut silently, so do not retry with it
    const requestedCount = intProperty(result, 'requested_count')
    if (requestedCount > 500) header += ` [requested ${requestedCount}, count is capped at 500 per call]`

    ctx.out(header)
    ctx.out('')

    for (const log of list) printLogEntry(ctx, log)
  } catch (error) {
    if (error instanceof ExitNow || !(error instanceof JsonSyntaxError)) throw error
    ctx.out(frame)
  }
}

function printLogEntry(ctx: RunContext, log: JsonElement): void {
  const timestamp = stringProperty(log, 'timestamp') ?? ''
  const level = stringProperty(log, 'level') ?? 'Info'
  const message = stringProperty(log, 'message') ?? ''
  const stackTrace = stringProperty(log, 'stackTrace')

  const indicator = levelIndicator(level)
  const time = isFilled(timestamp) ? `${timestamp} ` : ''
  ctx.out(`${time}${indicator} ${message}`)

  if (isFilled(stackTrace)) {
    for (const line of stackTrace.split('\n')) ctx.out(`    ${dotnetTrim(line)}`)
  }
}

/** `[ERR]` / `[WRN]` / `[INF]` / `[DBG]` for the usual levels; any other level is
 * shortened to its first three letters, upper-cased (Unity's "Log" prints `[LOG]`,
 * an assertion `[ASS]`). */
export function levelIndicator(level: string): string {
  switch (level.toLowerCase()) {
    case 'error':
      return '[ERR]'
    case 'warning':
    case 'warn':
      return '[WRN]'
    case 'info':
      return '[INF]'
    case 'debug':
      return '[DBG]'
    default:
      return `[${upperSimple(level).slice(0, Math.min(3, level.length))}]`
  }
}

/** level.ToUpperInvariant(), unit for unit. The invariant culture's casing is the
 * simple one-to-one mapping — ß stays ß, ﬁ stays ﬁ — where JavaScript's toUpperCase
 * spells them out (SS, FI). */
function upperSimple(text: string): string {
  let out = ''
  for (const character of text) {
    const upper = character.toUpperCase()
    out += upper.length === character.length ? upper : character
  }
  return out
}
