/** What execute_script / execute_code / execute_stdin print for a finished script —
 * one renderer for the three, because Unity answers all three with the same result:
 * success, the output the script logged, the objects it created, its return value,
 * errors, hints. A script-level failure leaves with exit code 1. */

import { EXIT_UNITY } from '../exitCodes.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { ExitNow } from '../context.ts'
import type { RunContext } from '../context.ts'
import { dotnetTrimEnd } from '../dotnetText.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import { formatObjectsSummary, intProperty, isFilled } from './shared.ts'

export function printScriptResult(ctx: RunContext, frame: string): void {
  // --json already marks a script-level failure (result.success false) with exit code 1
  if (emitRawJson(ctx, frame)) return
  if (processResponse(ctx, frame)) return

  try {
    const root = JsonElement.parse(frame)
    const result = root.get('result')
    if (result.kind !== 'object') {
      ctx.out(root.toString())
      return
    }

    const success = result.get('success').kind === 'true'
    if (success) {
      ctx.out('Script executed successfully.')
      printPersistenceNotice(ctx, result)

      // The output and the objects sit one level down
      const data = result.get('data')
      const hasData = data.kind === 'object'

      const output = hasData ? data.get('output') : JsonElement.UNDEFINED
      if (output.kind === 'array') {
        const lines = nonEmptyStrings(output)
        if (lines.length > 0) {
          ctx.out('\nOutput:')
          for (const line of lines) ctx.out(`  ${line}`)
        } else {
          // Said out loud: the script ran and logged nothing — the output was not swallowed
          ctx.out('\nOutput: (none — script ran but log()/print() was not reached)')
        }
        // Logging past the capture cap is dropped while the script itself finished normally
        const outputTruncated = intProperty(data, 'output_truncated')
        if (outputTruncated > 0) {
          ctx.out(`  (+${outputTruncated} more output lines not captured — per-script capture cap reached; narrow the logging to see all)`)
        }
      }

      const objects = hasData ? data.get('objects') : JsonElement.UNDEFINED
      if (objects.kind === 'array') {
        const list = objects.items()
        if (list.length > 0) {
          ctx.out(`\nObjects (${list.length}):`)
          for (const obj of list) ctx.out(`  - ${stringProperty(obj, 'name') ?? '?'} (${stringProperty(obj, 'path') ?? '?'})`)
          // Objects past the tracking cap were created all the same, they just are not listed
          const objectsTruncated = intProperty(data, 'objects_truncated')
          if (objectsTruncated > 0) ctx.out(`  (+${objectsTruncated} more objects created but not listed — tracking cap reached)`)
        }
      }

      if (hasData) {
        const returnValue = data.has('return_value') ? data.get('return_value') : data.get('returnValue')
        if (returnValue.kind !== 'undefined' && returnValue.kind !== 'null') ctx.out(`\nReturn value: ${returnValue.toString()}`)

        // Unity refused an operation the script asked for (saving a Prefab with a missing script, say)
        const unityErrors = data.get('unity_console_errors')
        if (unityErrors.kind === 'array') {
          const errors = nonEmptyStrings(unityErrors)
          if (errors.length > 0) {
            ctx.out(`\nUnity console errors (${errors.length}) — script ran but Unity rejected an operation:`, 'yellow')
            for (const error of errors) ctx.out(`  ! ${error}`, 'yellow')
          }
        }
      }
    } else {
      // A script-level failure is a failure for the shell too; the text keeps its shape
      ctx.out('Script execution failed.')
      printPersistenceNotice(ctx, result)
      ctx.exitCode = EXIT_UNITY

      // Errors and hints first: a scene-building script may have created a hundred
      // objects before it failed, and the error must not sit below that list
      printErrors(ctx, result)
      printHints(ctx, result)

      // What the script logged before it failed is kept — half a reconnaissance's
      // findings used to vanish with the failure. At most 200 lines here; the full
      // buffer is in --json
      const data = result.get('data')
      if (data.kind === 'object') {
        const output = data.get('output')
        if (output.kind === 'array') {
          const lines = nonEmptyStrings(output)
          const shown = lines.slice(0, 200)
          if (shown.length > 0) {
            ctx.out('\nOutput (printed before the failure):')
            for (const line of shown) ctx.out(`  ${line}`)
            if (lines.length > shown.length) ctx.out(`  ... (+${lines.length - shown.length} more output lines)`)
          }
          const truncated = data.get('output_truncated')
          if (truncated.kind === 'number' && truncated.getInt32() > 0) {
            ctx.out(`  (output_truncated: ${truncated.getInt32()} lines dropped by the output budget during execution)`)
          }
        }

        // The GameObjects created or modified before the failure, on one line (the
        // complete list is in --json; other created things are named by a hint)
        const objects = data.get('objects')
        if (objects.kind === 'array') {
          const names = objects.items().map((obj) => stringProperty(obj, 'name') ?? '?')
          if (names.length > 0) ctx.out(`\n${formatObjectsSummary(names, intProperty(data, 'objects_truncated'))}`)
        }
      }
    }

    // Hints come back on success as well; on failure they were printed right after the errors
    if (success) printHints(ctx, result)
  } catch (error) {
    if (error instanceof ExitNow || !(error instanceof JsonSyntaxError)) throw error
    ctx.out(frame)
  }
}

/** The strings of an array, empty ones left out. */
function nonEmptyStrings(array: JsonElement): string[] {
  return array.items().map((item) => item.readString()).filter((item): item is string => isFilled(item))
}

/** Changes that will not survive leaving Play mode are said so once, by the script. */
function printPersistenceNotice(ctx: RunContext, result: JsonElement): void {
  if (result.get('play_session_only').kind !== 'true') return
  const note = stringProperty(result, 'persistence_note')
  if (note === null) return
  ctx.out(`\nPlay session only: ${note}`)
}

/** The errors of a failed script: an `errors` array, or a single `error` object. */
function printErrors(ctx: RunContext, result: JsonElement): void {
  const errors = result.get('errors')
  const single = result.get('error')
  const list = errors.kind === 'array' ? errors.items() : single.kind === 'object' ? [single] : []
  if (list.length === 0) return
  ctx.out('\nErrors:')
  for (const error of list) printOneError(ctx, error)
}

/** One error: where it happened, the code it was in, the stack, the variables. */
function printOneError(ctx: RunContext, error: JsonElement): void {
  const line = intProperty(error, 'line')
  const column = intProperty(error, 'column')
  const message = stringProperty(error, 'message') ?? 'Unknown error'
  const stackTrace = stringProperty(error, 'stack_trace') ?? stringProperty(error, 'stackTrace')
  const code = stringProperty(error, 'code')

  let location = line > 0 ? `Line ${line}` : ''
  if (column > 0) location += `, Column ${column}`
  if (isFilled(location)) ctx.out(`  ${location}: ${message}`)
  else ctx.out(`  ${message}`)

  if (isFilled(code)) ctx.out(`    Code: ${code}`)
  if (isFilled(stackTrace)) ctx.out(`    ${stackTrace}`)

  const variableDump = stringProperty(error, 'variable_dump')
  if (isFilled(variableDump)) {
    ctx.out('    Variables:')
    for (const dumpLine of variableDump.split('\n')) ctx.out(`      ${dotnetTrimEnd(dumpLine)}`)
  }
}

/** The hints Unity attaches to a result, on success and failure alike. */
function printHints(ctx: RunContext, result: JsonElement): void {
  const hints = result.get('llm_hints')
  if (hints.kind !== 'array') return
  const list = hints.items()
  if (list.length === 0) return
  ctx.out('\nHints:')
  for (const hint of list) {
    const code = stringProperty(hint, 'code') ?? ''
    const message = stringProperty(hint, 'message') ?? ''
    const suggestion = stringProperty(hint, 'suggestion') ?? ''
    ctx.out(`  [${code}] ${message}`)
    if (isFilled(suggestion)) ctx.out(`    → ${suggestion}`)
  }
}
