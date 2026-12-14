/** `fill_input_field` (alias `fill`) — put a value into a TMP_InputField or an
 * InputField. Arrange semantics: a programmatic assignment, which bypasses the
 * character validation and the length limit; onEndEdit / onSubmit do not fire from
 * it — `--submit` fires them too. */

import { getFlag, parseFlags, tryParseInt32 } from '../args.ts'
import { ExitNow, exitWithCurrentCode, writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { boolProperty, jsonDocument, sendToUnity, stringOrArrayProperty, text } from './shared.ts'
import type { WireValue } from './shared.ts'

export const fillInputFieldCommand: UnityCommand = {
  validate: (params) => params.length > 0,

  async execute(params, ctx) {
    // The option sets are built with the default comparer: names are case-sensitive here
    const parsed = parseFlags(ctx, params, { known: ['--id', '--value', '--submit'], bool: ['--submit'], ignoreCase: false })
    if (parsed === undefined) return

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

    // Present but empty is a value (the field is cleared); absent is a usage error
    const value = getFlag(parsed, '--value')
    if (value === undefined) {
      writeError(ctx, '--value=<text> is required')
      return
    }
    parameters.push(['value', value])

    if (parsed.flags.has('--submit')) parameters.push(['submit', true])

    if (path === undefined && idText === undefined) {
      writeError(ctx, 'fill_input_field requires a target: <path> or --id=N')
      return
    }

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(ctx, connection, 'fill_inputfield', jsonDocument(parameters))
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
          writeError(ctx, stringProperty(result, 'error') ?? 'fill failed', 'unity')
          exitWithCurrentCode(ctx)
        }

        // The same value again is a no-op: nothing was assigned, no event fired
        if (!boolProperty(result, 'value_changed')) {
          ctx.out(`No change: ${text(result, 'target_path')} already had this value (no events fired)`)
          return
        }

        ctx.out(`Filled: ${text(result, 'target_path')} (type: ${text(result, 'field_type')}, was: ${stringProperty(result, 'previous_value') ?? "''"})`)
        ctx.out(`Events: ${stringOrArrayProperty(result, 'events_fired')}`)

        const note = stringProperty(result, 'note')
        if (note !== null) ctx.out(`Note: ${note}`)
      } catch (error) {
        if (error instanceof ExitNow) throw error
        ctx.out(response)
      }
    })
  },
}
