/** Helpers shared by the Unity commands (UnityCommandBase's protected statics). */

import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { tryParseInt32 } from '../args.ts'
import { writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import type { LiveConnection } from '../connection/manager.ts'
import { SCRIPT_EXECUTION_TIMEOUT_MS } from '../connection/manager.ts'
import { dotnetTrim } from '../dotnetText.ts'
import { formatSingle } from '../dotnetNumber.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import { quote, RawNumber, stringifyJson } from '../jsonText.ts'

/** Print a JSON document this side built — indented, snake_case field names
 * already written out, through the System.Text.Json-compatible writer. */
export function writeJson(ctx: RunContext, value: unknown): void {
  ctx.out(value === null || value === undefined ? 'null' : stringifyJson(value))
}

/** string isn't null or empty (and, for the type checker, is a string). */
export function isFilled(value: string | null | undefined): value is string {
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

// ── what goes on the wire ──────────────────────────────────────────────────────

/** A string as a parameter member (`null` for none), through the default encoder
 * the way System.Text.Json writes a property. */
export function jsonString(text: string | null): string {
  return text === null ? 'null' : quote(text, 'default')
}

/** A parameter object member by member, in declaration order — the way the C# CLI
 * lays its parameter class on the wire. Values arrive already serialized
 * ({@link jsonString}, `true`, a number, a nested document). */
export function jsonObject(members: readonly (readonly [string, string])[]): string {
  return `{${members.map(([name, value]) => `${quote(name, 'default')}:${value}`).join(',')}}`
}

/** A single-precision number of a parameter document — a `float` in the C# dictionary. */
export class Single {
  readonly value: number

  constructor(value: number) {
    this.value = value
  }
}

export type WireValue = string | boolean | number | Single

/** What System.Text.Json says when asked to write NaN or an infinity. */
export const NON_FINITE_JSON_MESSAGE =
  ".NET number values such as positive and negative infinity cannot be written as valid JSON. To make it work when using 'JsonSerializer', "
  + "consider specifying 'JsonNumberHandling.AllowNamedFloatingPointLiterals' (see https://learn.microsoft.com/dotnet/api/system.text.json.serialization.jsonnumberhandling)."

/** The parameters of the commands that fill a Dictionary<string, object?> and hand it
 * over as text (click_ui, fill_input_field, run_usl): only the members that were
 * given, in the order they were added, indented the way the C# engine serializes it,
 * strings through the default encoder. A single that is NaN or infinite cannot be
 * written: the serializer's refusal in its own words — build this inside the
 * connection wrapper's action, where the C# engine builds it, so the refusal is
 * reported the same way (a connection failure, exit code 3). */
export function jsonDocument(members: ReadonlyArray<readonly [string, WireValue]>): string {
  const document: Record<string, unknown> = {}
  for (const [name, value] of members) {
    document[name] = value instanceof Single ? new RawNumber(wireSingle(value.value)) : value
  }
  return stringifyJson(document, 'default')
}

/** A `float` as System.Text.Json writes it — or its refusal, when the value is NaN
 * or infinite. Call it where the C# engine serializes its parameters: inside the
 * connection wrapper's action, so the refusal is reported the same way. */
export function wireSingle(value: number): string {
  if (!Number.isFinite(value)) throw new Error(NON_FINITE_JSON_MESSAGE)
  return formatSingle(value)
}

/** A stub's task id and the envelope's timestamp, when both are given: what a caller
 * needs to print how to wait for the task. */
export function taskAnchor(root: JsonElement, result: JsonElement): { readonly taskId: string; readonly timestamp: string } | null {
  const taskId = stringProperty(result, 'task_id')
  const timestamp = stringProperty(root, 'timestamp')
  return isFilled(taskId) && isFilled(timestamp) ? { taskId, timestamp } : null
}

/** GetStringProperty inside a C# string interpolation: absent, null and of another
 * type all read as the empty string. */
export function text(obj: JsonElement, name: string): string {
  return stringProperty(obj, name) ?? ''
}

// ── --args / --args-file ───────────────────────────────────────────────────────

export type ScriptArgs = { readonly ok: true; readonly args: string | null } | { readonly ok: false }

/** The arguments of execute_script / execute_code / execute_stdin. --args-file wins
 * over --args (a file sidesteps how the shell eats backslashes before quotes); what
 * it holds is read as a dictionary of arguments and laid out again for the wire.
 * False = reported, the caller returns. */
export function parseScriptArgs(ctx: RunContext, argsFile: string | null, argsJson: string | null): ScriptArgs {
  let json = argsJson
  if (isFilled(argsFile)) {
    try {
      // File.ReadAllText consumes a byte-order mark; Node keeps it as a character
      json = readFileSync(resolve(ctx.cwd, argsFile), 'utf-8').replace(/^\uFEFF/, '')
    } catch (error) {
      writeError(ctx, `Failed to read --args-file '${argsFile}': ${error instanceof Error ? error.message : String(error)}`)
      return { ok: false }
    }
  }
  if (!isFilled(json)) return { ok: true, args: null }

  const strict = asArguments(json)
  if (strict.ok) return strict
  // What a shell hands over: outer quotes, backslash-escaped inner quotes
  const lenient = asArguments(normalizeJsonArgs(json))
  if (lenient.ok) return lenient
  writeError(ctx, `Invalid JSON for --args: ${lenient.problem}`)
  writeError(ctx, `Received: ${json}`)
  return { ok: false }
}

type ArgumentsRead = { readonly ok: true; readonly args: string | null } | { readonly ok: false; readonly problem: string }

/** A JSON object as Dictionary<string, object>, serialized again: a repeated key keeps
 * its first place and takes its last value; a string value is written as a .NET
 * string (default encoder, a lone surrogate as U+FFFD); every other value is copied
 * as it stood. A JSON null is no arguments at all. */
function asArguments(text: string): ArgumentsRead {
  let element: JsonElement
  try {
    element = JsonElement.parse(text)
  } catch (error) {
    if (!(error instanceof JsonSyntaxError)) throw error
    return { ok: false, problem: `the input is not valid JSON (${error.message})` }
  }
  if (element.kind === 'null') return { ok: true, args: null }
  if (element.kind !== 'object') return { ok: false, problem: 'the JSON value is not an object of arguments' }

  const unique = new Map(element.properties())
  const members = [...unique].map(([name, value]) => {
    const decoded = value.decodedText()
    return `${quote(name, 'default')}:${decoded === null ? value.raw : quote(decoded, 'default')}`
  })
  return { ok: true, args: `{${members.join(',')}}` }
}

/** The PowerShell / CMD shapes an argument arrives in: outer single or double
 * quotes, backslash-escaped quotes inside. */
function normalizeJsonArgs(argsJson: string): string {
  let text = dotnetTrim(argsJson)
  // A lone quote character starts AND ends with itself: only a real pair is
  // stripped — a single one goes to the JSON parser and its usage error
  if (text.length >= 2 && text.startsWith('\'') && text.endsWith('\'')) text = text.slice(1, -1)
  else if (text.length >= 2 && text.startsWith('"') && text.endsWith('"')) text = text.slice(1, -1)
  return text.replaceAll('\\"', '"')
}
