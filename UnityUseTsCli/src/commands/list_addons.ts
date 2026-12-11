/** `list_addons` — the UCMD addons Unity found in the project, with their metadata. */

import { getFlag, parseFlags } from '../args.ts'
import { ExitNow, writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { emitRawJson, processResponse } from '../envelope.ts'
import { JsonElement } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { isFilled, sendToUnity } from './shared.ts'

export const listAddonsCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, { known: ['--query', '-q'], ignoreCase: true })
    if (parsed === undefined) return

    const query = getFlag(parsed, '--query', '-q') ?? null

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(ctx, connection, 'list_addons', { query })
      if (response === null) return
      printAddons(ctx, response)
    })
  },
}

function printAddons(ctx: RunContext, frame: string): void {
  if (emitRawJson(ctx, frame)) return
  if (processResponse(ctx, frame)) return

  try {
    const result = JsonElement.parse(frame).get('result')
    // No result at all is "unexpected format"; a result that is not an object refuses
    // the read below, and that is "failed to parse" — the C# condition short-circuits the same way
    if (result.kind === 'undefined') {
      writeError(ctx, 'Unexpected response format from Unity', 'protocol')
      return
    }
    const addons = result.get('addons')
    if (addons.kind !== 'array') {
      writeError(ctx, 'Unexpected response format from Unity', 'protocol')
      return
    }

    const list = addons.items()
    if (list.length === 0) {
      ctx.out('No addons found.')
      return
    }

    ctx.out(`Available addons (${list.length}):`)
    ctx.out('')
    for (const addon of list) printAddon(ctx, addon)
  } catch (error) {
    if (error instanceof ExitNow) throw error
    writeError(ctx, `Failed to parse addon list: ${error instanceof Error ? error.message : String(error)}`, 'protocol')
  }
}

function printAddon(ctx: RunContext, addon: JsonElement): void {
  ctx.out(`  ${textOf(addon, 'name')}`)

  const description = addon.get('description')
  if (description.kind !== 'undefined' && isFilled(description.readString())) ctx.out(`    ${description.getString()}`)

  const category = addon.get('category')
  if (category.kind !== 'undefined' && isFilled(category.readString())) ctx.out(`    Category: ${category.getString()}`)

  const path = addon.get('path')
  if (path.kind !== 'undefined') ctx.out(`    Path: ${path.readString() ?? ''}`)

  const parameters = addon.get('parameters')
  if (parameters.kind === 'array') {
    const list = parameters.items()
    if (list.length > 0) ctx.out(`    Parameters: ${list.map(parameterText).join(', ')}`)
  }

  ctx.out('')
}

/** `name: type = default`. */
function parameterText(param: JsonElement): string {
  const text = `${textOf(param, 'name')}: ${textOf(param, 'type')}`
  const defaultValue = param.get('default_value')
  return defaultValue.kind !== 'undefined' && isFilled(defaultValue.readString()) ? `${text} = ${defaultValue.getString()}` : text
}

/** C#'s `TryGetProperty(name, out v) ? v.GetString() : ""`: absent and null both read as nothing. */
function textOf(obj: JsonElement, name: string): string {
  const value = obj.get(name)
  return value.kind === 'undefined' ? '' : (value.readString() ?? '')
}
