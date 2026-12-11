/** `refresh_assets` — make Unity refresh the asset database, which triggers script compilation.
 *
 * Asynchronous: the answer is a stub with a task_id while the refresh runs on later
 * editor frames. The envelope timestamp is the re-entry anchor for waiting on it. */

import { writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { emitRawJson, processResponse } from '../envelope.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { sendToUnity } from './shared.ts'

export const refreshAssetsCommand: UnityCommand = {
  validate: () => true,

  // Any arguments are ignored — the C# action takes none
  async execute(_params, ctx) {
    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(ctx, connection, 'refresh_assets')
      if (response === null) return

      try {
        if (processResponse(ctx, response)) return

        const shape = readRefreshResponse(JsonElement.parse(response))
        if (!shape.ok) {
          writeError(ctx, `Invalid refresh_assets response shape: ${shape.error}`, 'protocol')
          return
        }

        // --json validates the shape first: a late ping or another body must not pass as a successful refresh
        if (emitRawJson(ctx, response)) return

        ctx.out(shape.message)
        ctx.out(`Task: ${shape.taskId}`)
        ctx.out(`script_compile: ${shape.state}`)
        if (shape.note !== null) ctx.out(shape.note)
        ctx.out(`timestamp: ${shape.timestamp}`)
        ctx.out(
          `Wait: UnityUse await_log --filter "task completed id=${shape.taskId}" --since "${shape.timestamp}" --timeout 120`,
        )
      } catch (error) {
        if (error instanceof JsonSyntaxError) {
          writeError(ctx, `Invalid refresh_assets response JSON: ${error.message}`, 'protocol')
          return
        }
        throw error
      }
    })
  },
}

type RefreshResponse =
  | { readonly ok: true; readonly taskId: string; readonly message: string; readonly timestamp: string; readonly state: string; readonly note: string | null }
  | { readonly ok: false; readonly error: string }

/** The fields the text output needs, each one checked to be what it should be. */
function readRefreshResponse(root: JsonElement): RefreshResponse {
  const result = root.get('result')
  if (result.kind !== 'object') return { ok: false, error: 'missing result object' }
  if (result.get('success').kind !== 'true') return { ok: false, error: 'result.success is not true' }

  const taskId = sayingString(result, 'task_id')
  if (taskId === null) return { ok: false, error: 'missing result.task_id' }
  const message = exactString(result, 'message')
  if (message === null) return { ok: false, error: 'missing result.message' }
  const timestamp = sayingString(root, 'timestamp')
  if (timestamp === null) return { ok: false, error: 'missing envelope timestamp' }

  const compile = result.get('script_compile')
  const state = compile.kind === 'object' ? exactString(compile, 'state') : null
  if (state === null) return { ok: false, error: 'missing result.script_compile.state' }
  const note = compile.get('note')

  return { ok: true, taskId, message, timestamp, state, note: note.kind === 'string' ? note.getString() : null }
}

/** A string property that says something (not null, not whitespace only). */
function sayingString(obj: JsonElement, name: string): string | null {
  const value = exactString(obj, name)
  return value === null || value.trim() === '' ? null : value
}

function exactString(obj: JsonElement, name: string): string | null {
  const value = obj.get(name)
  return value.kind === 'string' ? value.getString() : null
}
