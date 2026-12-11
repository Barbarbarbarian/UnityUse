/** Helpers shared by the Unity commands (UnityCommandBase's protected statics). */

import { tryParseInt32 } from '../args.ts'
import { writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import type { LiveConnection } from '../connection/manager.ts'
import { SCRIPT_EXECUTION_TIMEOUT_MS } from '../connection/manager.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import { stringifyJson } from '../jsonText.ts'

/** Print a JSON document this side built — indented, snake_case field names
 * already written out, through the System.Text.Json-compatible writer. */
export function writeJson(ctx: RunContext, value: unknown): void {
  ctx.out(value === null || value === undefined ? 'null' : stringifyJson(value))
}

export function isFilled(value: string | null | undefined): boolean {
  return value !== null && value !== undefined && value !== ''
}

/** Send a command. "No response from Unity" is reported and reads as null: the
 * caller returns right there, as every C# command does. */
export async function sendToUnity(
  ctx: RunContext,
  connection: LiveConnection,
  command: string,
  parameters: object | string | null = null,
  timeoutMs?: number,
): Promise<string | null> {
  const response = await connection.sendCommand(command, parameters, timeoutMs)
  if (response === null) writeError(ctx, 'No response from Unity', 'connection')
  return response
}

/** GetBoolProperty: true only for a JSON `true`; absent or anything else reads false. */
export function boolProperty(obj: JsonElement, name: string): boolean {
  const property = obj.get(name)
  return property.kind === 'true'
}

/** GetNullableBoolProperty: a JSON boolean as itself, anything else "not given". */
export function nullableBoolProperty(obj: JsonElement, name: string): boolean | null {
  const property = obj.get(name)
  if (property.kind === 'true') return true
  if (property.kind === 'false') return false
  return null
}

/** GetIntProperty: a number property read as int32; absent or not a number reads 0. */
export function intProperty(obj: JsonElement, name: string): number {
  const property = obj.get(name)
  return property.kind === 'number' ? property.getInt32() : 0
}

/** A "string or string array" property on one line: the string as it is, an array
 * joined with commas; absent or another type reads "-" (click_ui's handlers_invoked,
 * fill_input_field's events_fired). */
export function stringOrArrayProperty(obj: JsonElement, name: string): string {
  const property = obj.get(name)
  if (property.kind === 'string') return property.getString()
  if (property.kind === 'array') {
    return property.items().map((item) => (item.kind === 'null' ? '' : item.getString())).join(',')
  }
  return '-'
}

/** --timeout for the execute commands: seconds, 1-3600. The C# default is 30 s.
 * -1 means "reported" (cli, exit 2): the caller returns. */
export function parseTimeoutFlagMs(ctx: RunContext, raw: string | undefined): number {
  if (raw === undefined) return SCRIPT_EXECUTION_TIMEOUT_MS
  const seconds = tryParseInt32(raw)
  if (seconds === undefined || seconds < 1 || seconds > 3600) {
    writeError(
      ctx,
      `Invalid --timeout '${raw}' (expected seconds 1-3600; default 30). `
      + 'For longer jobs sink the async work into package Editor code and poll a log marker via get_logs --filter',
    )
    return -1
  }
  return seconds * 1000
}

/** The object rows of a disclosure (which objects a failed script had already
 * created or modified): the count and the last three names — the full list is in --json. */
export function formatObjectsSummary(names: readonly string[], truncatedCreations: number): string {
  const truncated = Math.max(0, truncatedCreations)
  const shown = names.slice(Math.max(0, names.length - 3))
  const detail = shown.length === 0
    ? ''
    : names.length > 3
      ? ` (last: ${shown.join(', ')} — the full list is in --json)`
      : ` (${shown.join(', ')})`
  const truncation = truncated > 0 ? ` [+${truncated} creations not listed by the 200-entry budget]` : ''
  return `Objects created/modified before the failure: ${names.length + truncated}${detail}${truncation}`
}

/** The text rendering of an asynchronous stub (scan_tests / run_tests answer at
 * once with a task_id; the result comes later and is polled for). */
export function printTestTaskStub(ctx: RunContext, frame: string): void {
  if (emitRawJson(ctx, frame)) return
  if (processResponse(ctx, frame)) return

  try {
    const root = JsonElement.parse(frame)
    const result = root.get('result')
    if (result.kind !== 'object') return

    const status = stringProperty(result, 'status') ?? ''
    const message = stringProperty(result, 'message') ?? ''
    const taskId = stringProperty(result, 'task_id')
    const timestamp = stringProperty(root, 'timestamp')

    if (status === 'error') {
      writeError(ctx, message, 'unity')
      return
    }

    ctx.out(message)
    if (isFilled(taskId) && isFilled(timestamp)) {
      ctx.out(`Task: ${taskId}`)
      ctx.out(`Wait: UnityUse await_log --filter "task completed id=${taskId}" --since "${timestamp}"`)
    }
  } catch (error) {
    if (error instanceof JsonSyntaxError) ctx.out(frame)
    else throw error
  }
}
