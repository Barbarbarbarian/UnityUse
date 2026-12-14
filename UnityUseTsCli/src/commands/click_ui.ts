/** `click_ui` (alias `click`) — click a uGUI element by path or instance id, or at an
 * explicit screen position. The dispatch backend computes the target's screen center,
 * checks what the EventSystem raycast has on top, then sends the pointer event
 * sequence — it exercises the handlers, not the input modules. */

import { getFlag, parseFlags, tryParseInt32 } from '../args.ts'
import { ExitNow, exitWithCurrentCode, writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { formatFixed } from '../dotnetNumber.ts'
import { tryParseSingle } from '../dotnetText.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { boolProperty, isFilled, jsonDocument, sendToUnity, Single, stringOrArrayProperty, taskAnchor, text } from './shared.ts'
import type { WireValue } from './shared.ts'

export const clickUiCommand: UnityCommand = {
  validate: (params) => params.length > 0,

  async execute(params, ctx) {
    // The option sets are built with the default comparer: names are case-sensitive here
    const parsed = parseFlags(ctx, params, {
      known: ['--id', '--pos', '--button', '--no-raycast', '--require-hit', '--real', '--space'],
      bool: ['--no-raycast', '--require-hit', '--real'],
      ignoreCase: false,
    })
    if (parsed === undefined) return

    // Only what was given goes on the wire, in the order it was read
    const parameters: (readonly [string, WireValue])[] = []
    const path = parsed.positionals[0]
    if (path !== undefined) parameters.push(['path', path])

    const idText = getFlag(parsed, '--id')
    if (idText !== undefined) {
      const id = tryParseInt32(idText)
      if (id === undefined) {
        writeError(ctx, `Invalid value for --id: '${idText}' (expected an integer InstanceId; use a path positional for paths)`)
        return
      }
      parameters.push(['instance_id', id])
    }

    let atPosition = false
    const position = getFlag(parsed, '--pos')
    if (isFilled(position)) {
      const parts = position.split(',')
      const x = parts.length === 2 ? tryParseSingle(parts[0]!) : undefined
      const y = parts.length === 2 ? tryParseSingle(parts[1]!) : undefined
      if (x === undefined || y === undefined) {
        writeError(ctx, `Invalid --pos format '${position}'. Expected --pos=x,y (e.g. --pos=960,540)`)
        return
      }
      parameters.push(['x', new Single(x)], ['y', new Single(y)])
      atPosition = true
    }

    const button = getFlag(parsed, '--button')
    if (button !== undefined) parameters.push(['button', button])
    if (parsed.flags.has('--no-raycast')) parameters.push(['no_raycast', true])
    if (parsed.flags.has('--require-hit')) parameters.push(['require_hit', true])
    if (parsed.flags.has('--real')) parameters.push(['real', true])
    const space = getFlag(parsed, '--space')
    if (space !== undefined) parameters.push(['space', space])

    if (path === undefined && idText === undefined && !atPosition) {
      writeError(ctx, 'click_ui requires a target: <path>, --id=N, or --pos=x,y')
      return
    }

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(ctx, connection, 'click_ui', jsonDocument(parameters))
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
          writeError(ctx, stringProperty(result, 'error') ?? 'click failed', 'unity')
          exitWithCurrentCode(ctx)
        }

        ctx.out(`Clicked: ${text(result, 'target_path')} at ${formatPosition(result)} (backend: ${text(result, 'backend')})`)
        const anchor = taskAnchor(root, result)
        if (anchor !== null) {
          ctx.out(`Task: ${anchor.taskId} (wait: await_log --filter "task completed id=${anchor.taskId}" --since "${anchor.timestamp}")`)
        }

        const raycastTop = stringProperty(result, 'raycast_top_path')
        if (raycastTop !== null) ctx.out(`Raycast top: ${raycastTop}`)
        const warning = stringProperty(result, 'warning')
        if (warning !== null) ctx.out(`Warning: ${warning}`)

        ctx.out(`Handlers: ${stringOrArrayProperty(result, 'handlers_invoked')}`)
      } catch (error) {
        if (error instanceof ExitNow) throw error
        ctx.out(response)
      }
    })
  },
}

/** screen_pos as "(x,y)" in whole pixels; anything else "(?,?)". */
function formatPosition(result: JsonElement): string {
  const position = result.get('screen_pos')
  if (position.kind === 'array' && position.length === 2) {
    const x = formatFixed(Math.fround(position.at(0)!.getSingle()), 0)
    const y = formatFixed(Math.fround(position.at(1)!.getSingle()), 0)
    return `(${x},${y})`
  }
  return '(?,?)'
}
