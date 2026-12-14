/** `run_usl` (alias `usl`) — submit a .usl input script for frame-driven execution.
 *
 * One accepted run is one task: the answer is a stub, the outcome lands in the log
 * ("task completed id=<task_id>"). The submission itself parses synchronously —
 * every syntax error is reported at once and nothing starts. */

import { getFlag, parseFlags, tryParseInt32 } from '../args.ts'
import { ExitNow, exitWithCurrentCode, writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { formatCustom } from '../dotnetNumber.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { boolProperty, jsonDocument, sendToUnity, taskAnchor, text } from './shared.ts'
import type { WireValue } from './shared.ts'

export const uslCommand: UnityCommand = {
  validate: (params) => params.length > 0,

  async execute(params, ctx) {
    // The option sets are built with the default comparer: names are case-sensitive here
    const parsed = parseFlags(ctx, params, {
      known: ['--code', '--timeout', '--no-pause', '--delete-on-success', '--backend'],
      bool: ['--no-pause', '--delete-on-success'],
      ignoreCase: false,
    })
    if (parsed === undefined) return

    // Only what was given goes on the wire, in the order it was read
    const parameters: (readonly [string, WireValue])[] = []
    const scriptPath = parsed.positionals[0]
    if (scriptPath !== undefined) parameters.push(['script_path', scriptPath])
    const code = getFlag(parsed, '--code')
    if (code !== undefined) parameters.push(['code', code])
    // Read leniently: a --timeout that is not an integer is ignored, not reported
    const timeout = tryParseInt32(getFlag(parsed, '--timeout') ?? '')
    if (timeout !== undefined) parameters.push(['timeout_sec', timeout])
    // The switches are asked only whether they are there: --no-pause=false pauses too
    if (parsed.flags.has('--no-pause')) parameters.push(['pause_on_finish', false])
    if (parsed.flags.has('--delete-on-success')) parameters.push(['delete_on_success', true])
    const backend = getFlag(parsed, '--backend')
    if (backend !== undefined) parameters.push(['backend', backend])

    if (scriptPath === undefined && code === undefined) {
      writeError(ctx, 'run_usl requires a script: <file> or --code=<source>')
      return
    }

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(ctx, connection, 'run_usl', jsonDocument(parameters))
      if (response === null) return

      // A reader that trips on the response's shape: the response itself is the output
      try {
        if (emitRawJson(ctx, response)) return
        if (processResponse(ctx, response)) return

        const root = JsonElement.parse(response)
        const result = root.get('result')
        if (result.kind === 'undefined') {
          ctx.out(response)
          return
        }

        if (!boolProperty(result, 'success')) {
          // The script did not parse: every error, then the one-line refusal
          const parseErrors = result.get('parse_errors')
          if (parseErrors.kind === 'array') {
            for (const error of parseErrors.items()) {
              const line = error.get('line')
              const message = error.get('message')
              const hint = error.get('hint')
              ctx.out(`  L${line.kind === 'undefined' ? 0 : line.getInt32()}: ${message.kind === 'undefined' ? '' : (message.readString() ?? '')}`)
              const hintText = hint.kind === 'undefined' ? null : hint.readString()
              if (hintText !== null) ctx.out(`      hint: ${hintText}`)
            }
          }
          writeError(ctx, stringProperty(result, 'error') ?? 'run_usl failed', 'unity')
          exitWithCurrentCode(ctx)
        }

        ctx.out(`Started: ${numberText(result.get('total_lines'))} lines (backend: ${text(result, 'backend')})`)
        const anchor = taskAnchor(root, result)
        if (anchor !== null) {
          ctx.out(`Task: ${anchor.taskId}`)
          ctx.out(`Wait: UnityUse await_log --filter "task completed id=${anchor.taskId}" --since "${anchor.timestamp}"`)
        }
        ctx.out(`Script: ${stringProperty(result, 'script_path') ?? '(inline code)'}`)
      } catch (error) {
        if (error instanceof ExitNow) throw error
        ctx.out(response)
      }
    })
  },
}

/** A number through "0.#", a string as it stands, anything else "". */
function numberText(element: JsonElement): string {
  if (element.kind === 'number') return formatCustom(element.getDouble(), 0, 1)
  return element.kind === 'string' ? (element.readString() ?? '') : ''
}
