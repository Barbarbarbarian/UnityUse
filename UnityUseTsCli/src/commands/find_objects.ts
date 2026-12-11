/** `find_objects` (alias `find`) — search the loaded scenes by name and/or component type.
 *
 * The scope covers every loaded scene and the DontDestroyOnLoad scene; a path there
 * comes back as a `scene:DontDestroyOnLoad/...` address that can be fed straight back in. */

import { getBoolFlag, getFlag, parseFlags, parseNullableIntFlag, parseIntFlag, parseBoolFlag } from '../args.ts'
import { ExitNow, writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { boolProperty, isFilled, sendToUnity } from './shared.ts'

export const findObjectsCommand: UnityCommand = {
  validate: (params) => params.length > 0,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, {
      known: ['-r', '--regex', '--use_regex', '-t', '--type', '-p', '--path', '--id', '--instance_id', '--include-inactive', '--max-results', '--max_results'],
      bool: ['-r', '--regex', '--use_regex'],
      ignoreCase: true,
    })
    if (parsed === undefined) return

    const query = parsed.positionals[0] ?? null
    const useRegex = getBoolFlag(ctx, parsed, '-r', '--regex', '--use_regex')
    const type = getFlag(parsed, '-t', '--type') ?? null
    const path = getFlag(parsed, '-p', '--path') ?? null

    const instanceId = parseNullableIntFlag(ctx, getFlag(parsed, '--id', '--instance_id'), '--id')
    if (!instanceId.ok) return
    const includeInactive = parseBoolFlag(ctx, getFlag(parsed, '--include-inactive'), '--include-inactive', true)
    if (!includeInactive.ok) return
    const maxResults = parseIntFlag(ctx, getFlag(parsed, '--max-results', '--max_results'), '--max-results', 100)
    if (!maxResults.ok) return

    await runWithConnection(ctx, async (connection) => {
      // Property order is the C# parameter class's, so the wire text matches too
      const response = await sendToUnity(ctx, connection, 'find_objects', {
        query: query ?? '',
        use_regex: useRegex,
        type,
        include_inactive: includeInactive.value,
        max_results: maxResults.value,
        path,
        instance_id: instanceId.value,
      })
      if (response === null) return
      printFindResults(ctx, response, query, type, path, instanceId.value)
    })
  },
}

function printFindResults(
  ctx: RunContext,
  frame: string,
  query: string | null,
  type: string | null,
  path: string | null,
  instanceId: number | null,
): void {
  if (emitRawJson(ctx, frame)) return
  if (processResponse(ctx, frame)) return

  try {
    const root = JsonElement.parse(frame)
    const result = root.get('result')
    if (result.kind !== 'object') {
      ctx.out(root.toString())
      return
    }

    const count = intPropertyOrZero(result, 'count')

    const descriptions: string[] = []
    if (isFilled(query)) descriptions.push(`name matching "${query}"`)
    if (isFilled(type)) descriptions.push(`type "${type}"`)
    const descStr = descriptions.length > 0 ? ` with ${descriptions.join(' and ')}` : ''

    let scopeStr = ''
    if (instanceId !== null) scopeStr = ` under object (instance_id: ${instanceId})`
    else if (isFilled(path)) scopeStr = ` under "${path}"`

    ctx.out(`Found ${count} object(s)${descStr}${scopeStr}:`)

    const truncated = result.get('truncated')
    if (truncated.kind !== 'undefined' && truncated.getBoolean()) {
      ctx.out('  (results truncated, try --max-results=N to see more)')
    }

    const results = result.get('results')
    if (results.kind === 'array') {
      for (const obj of results.items()) {
        const objPath = stringProperty(obj, 'path') ?? '?'
        ctx.out(`  ${objPath}${boolProperty(obj, 'active') ? '' : ' [inactive]'}`)
      }
    }
  } catch (error) {
    if (error instanceof ExitNow || !(error instanceof JsonSyntaxError)) throw error
    ctx.out(frame)
  }
}

/** `TryGetProperty("count") ? GetInt32() : 0`. */
function intPropertyOrZero(obj: JsonElement, name: string): number {
  const value = obj.get(name)
  return value.kind === 'undefined' ? 0 : value.getInt32()
}
