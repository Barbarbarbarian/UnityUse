/** `profile_analyze` (alias `profile`) — read Unity's Profiler buffer and lay out the
 * worst frames. Timing is a human's call: the recording is started in the Profiler
 * window, this only reads what the buffer holds. */

import { getFlag, parseIntFlag, parseFlags } from '../args.ts'
import type { RunContext } from '../context.ts'
import { writeError } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { formatCustom } from '../dotnetNumber.ts'
import { emitRawJson, processResponse, stringifyElementIndented, stringProperty } from '../envelope.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import { INCOMPLETE_UTF16_MESSAGE } from '../jsonText.ts'
import type { UnityCommand } from './index.ts'
import { boolProperty, intProperty, isFilled, jsonObject, jsonString, sendToUnity, text } from './shared.ts'

export const profileAnalyzeCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, { known: ['--frames', '--top', '--dump'], bool: ['--dump'], ignoreCase: true })
    if (parsed === undefined) return

    const frames = parseIntFlag(ctx, getFlag(parsed, '--frames'), '--frames', 120)
    if (!frames.ok) return
    const top = parseIntFlag(ctx, getFlag(parsed, '--top'), '--top', 3)
    if (!top.ok) return

    // A bare --dump records itself as "true": the report goes where Unity files it by default
    let dumpPath: string | null = null
    const dump = getFlag(parsed, '--dump')
    if (dump !== undefined) dumpPath = dump === 'true' ? 'auto' : dump

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(
        ctx,
        connection,
        'profile_analyze',
        jsonObject([
          ['frames', String(frames.value)],
          ['top', String(top.value)],
          ['dump_path', jsonString(dumpPath)],
        ]),
      )
      if (response === null) return
      printAnalysis(ctx, response)
    })
  },
}

function printAnalysis(ctx: RunContext, frame: string): void {
  if (emitRawJson(ctx, frame)) return
  if (processResponse(ctx, frame)) return

  try {
    const root = JsonElement.parse(frame)
    const result = root.get('result')
    if (result.kind !== 'object') {
      ctx.out(root.toString())
      return
    }

    // The command answered; the analysis itself did not work
    if (result.get('success').kind === 'false') {
      writeError(ctx, stringProperty(result, 'error') ?? 'Unknown error', 'unity')
      return
    }

    const capture = result.get('capture')
    if (capture.kind === 'object') {
      ctx.out(`Profiler window: ${intProperty(capture, 'frames_scanned')} frames [${intProperty(capture, 'first_frame')} .. ${intProperty(capture, 'last_frame')}]`)
      if (!boolProperty(capture, 'gpu_time_available')) {
        ctx.out('(gpu time unavailable — ask the user to enable the GPU Profiler module in the Profiler window and re-record if GPU-side analysis is needed; gpu_ms=0 means unmeasured)')
      }
      if (!boolProperty(capture, 'is_recording')) {
        ctx.out('(not currently recording — buffer data may be stale; confirm with the user which scenario was recorded)')
      }
    }

    const window = result.get('window')
    if (window.kind === 'object') {
      ctx.out(`Frame time (ms): min ${ms(window, 'min_ms')} | avg ${ms(window, 'avg_ms')} | max ${ms(window, 'max_ms')}`)
    }
    if (boolProperty(result, 'truncated')) ctx.out('(window truncated: scan budget exceeded or buffer rolled off)')

    const worstFrames = result.get('worst_frames')
    if (worstFrames.kind === 'array') {
      let rank = 1
      for (const worst of worstFrames.items()) {
        ctx.out('')
        ctx.out(`--- Worst #${rank++} · frame ${intProperty(worst, 'frame_index')} · ${ms(worst, 'total_ms')}ms · gpu ${ms(worst, 'gpu_ms')}ms ---`)

        if (boolProperty(worst, 'wait_dominant')) {
          ctx.out(`  [wait-dominant ${ms(worst, 'wait_pct_of_frame')}%] if the previous frame is also slow, the culprit is THERE (one-off CPU submit); only window-wide waiting means GPU bound.`)
        }

        const neighbors = worst.get('neighbor_frames')
        if (neighbors.kind === 'array' && neighbors.length > 0) {
          ctx.out(`  neighbors: ${neighbors.items().map((neighbor) => `${intProperty(neighbor, 'frame_index')}:${ms(neighbor, 'ms')}`).join('  ')}`)
        }

        printFlatList(ctx, worst, 'user_markers', 'User-code markers:')

        if (boolProperty(worst, 'render_thread_available')) {
          printFlatList(ctx, worst, 'render_markers', `Render thread (${ms(worst, 'render_thread_ms')}ms) top self:`)
        } else {
          const note = stringProperty(worst, 'render_thread_note')
          if (isFilled(note)) ctx.out(`  (render thread not found; probed: ${note})`)
        }

        const frameLogs = worst.get('frame_logs')
        if (frameLogs.kind === 'array' && (frameLogs.length > 0 || intProperty(worst, 'frame_logs_total') > 0)) {
          const total = intProperty(worst, 'frame_logs_total')
          ctx.out(`Frame logs (${frameLogs.length}/${total}):`)
          for (const log of frameLogs.items()) ctx.out(`  [${stringProperty(log, 'level') ?? '?'}] ${stringProperty(log, 'message') ?? ''}`)
          if (total > frameLogs.length) ctx.out(`  ...(${total - frameLogs.length} more — see get_logs)`)
        }

        const hotPath = worst.get('hot_path')
        if (hotPath.kind === 'array') {
          ctx.out('Hot path:')
          for (const step of hotPath.items()) {
            ctx.out(
              `${' '.repeat(2 + intProperty(step, 'depth') * 2)}${stringProperty(step, 'marker') ?? ''}  `
                + `total ${ms(step, 'total_ms')}ms  self ${ms(step, 'self_ms')}ms  ${ms(step, 'pct_of_frame')}%`,
            )
          }
        }

        printFlatList(ctx, worst, 'top_self_time', 'Top self time:')
        printFlatList(ctx, worst, 'top_gc_alloc', 'Top GC alloc:')
      }
    }

    const dumpPath = stringProperty(result, 'dump_path')
    if (isFilled(dumpPath)) ctx.out(`\nDump written: ${dumpPath}`)
    const dumpError = stringProperty(result, 'dump_error')
    if (isFilled(dumpError)) ctx.out(`\nDump failed: ${dumpError}`)

    // The complete analysis, for a machine to read
    ctx.out('')
    ctx.out(stringifyElementIndented(root))
  } catch (error) {
    // A response that is not JSON, or one whose text cannot be written back (an
    // unterminated UTF-16 pair): printed as it came
    if (error instanceof JsonSyntaxError || (error instanceof Error && error.message === INCOMPLETE_UTF16_MESSAGE)) {
      ctx.out(frame)
      return
    }
    throw error
  }
}

/** A flat marker list: "marker  calls N  self Xms  total Yms  gc ZB". Nothing when the property is no array. */
function printFlatList(ctx: RunContext, frame: JsonElement, property: string, title: string): void {
  const list = frame.get(property)
  if (list.kind !== 'array') return

  ctx.out(title)
  for (const marker of list.items()) {
    ctx.out(
      `  ${text(marker, 'marker')}  calls ${intProperty(marker, 'count')}  `
        + `self ${ms(marker, 'self_ms')}ms  total ${ms(marker, 'total_ms')}ms  gc ${ms(marker, 'gc_bytes')}B`,
    )
  }
}

/** A number through "0.0##" — one decimal at least, three at most; anything else
 * (absent included) reads "0". */
function ms(obj: JsonElement, name: string): string {
  const property = obj.get(name)
  return property.kind === 'number' ? formatCustom(property.getDouble(), 1, 3) : '0'
}
