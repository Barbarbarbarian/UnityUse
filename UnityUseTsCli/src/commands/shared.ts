/** Helpers shared by the Unity commands (UnityCommandBase's protected statics). */

import type { RunContext } from '../context.ts'
import { stringifyJson } from '../jsonText.ts'

/** Print a JSON document this side built — indented, snake_case field names
 * already written out, through the System.Text.Json-compatible writer. */
export function writeJson(ctx: RunContext, value: unknown): void {
  ctx.out(value === null || value === undefined ? 'null' : stringifyJson(value))
}

export function isFilled(value: string | null | undefined): boolean {
  return value !== null && value !== undefined && value !== ''
}
