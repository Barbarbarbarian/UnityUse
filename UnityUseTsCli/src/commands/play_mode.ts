/** `play_mode` — enter or leave Play mode in the Editor.
 *
 * "Respond first, switch next frame": the command answers with a stub at once, the
 * switch is scheduled after it. Both directions trigger a domain reload — the pipe
 * disconnects for a moment and comes back. */

import { getFlag, parseFlags } from '../args.ts'
import { exitWithCurrentCode, ExitNow } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { isFilled, sendToUnity } from './shared.ts'

export const playModeCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    // The C# original builds its option set with the default comparer: --ACTION is unknown here
    const parsed = parseFlags(ctx, params, { known: ['--action'], ignoreCase: false })
    if (parsed === undefined) {
      exitWithCurrentCode(ctx)
      return
    }

    const action = getFlag(parsed, '--action') ?? 'toggle'

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(ctx, connection, 'play_mode', { action })
      if (response === null) return

      try {
        if (emitRawJson(ctx, response)) return
        if (processResponse(ctx, response)) return

        const root = JsonElement.parse(response)
        const result = root.get('result')
        // A response without a result has nothing to say
        if (result.kind === 'undefined') return

        const message = stringProperty(result, 'message')
        if (message !== null) ctx.out(message)
        const taskId = stringProperty(result, 'task_id')
        const timestamp = stringProperty(root, 'timestamp')
        if (isFilled(taskId) && isFilled(timestamp)) {
          ctx.out(`Task: ${taskId}`)
          ctx.out(`Wait: UnityUse await_log --filter "task completed id=${taskId}" --since "${timestamp}" --timeout 150`)
        }
      } catch (error) {
        if (error instanceof ExitNow) throw error
        ctx.out(response)
      }
    })
  },
}
