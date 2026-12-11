/** `find_references` (alias `xref`) — the scene objects that reference a target GameObject. */

import { getFlag, parseFlags, tryParseInt32 } from '../args.ts'
import { ExitNow } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { sendToUnity } from './shared.ts'

export const findReferencesCommand: UnityCommand = {
  validate: (params) => params.length > 0,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, { known: ['--id', '--instance_id', '--max', '--max_results'], ignoreCase: true })
    if (parsed === undefined) return

    // Unquoted words are one path ("Main Camera")
    const targetPath = parsed.positionals.length > 0 ? parsed.positionals.join(' ') : null
    let instanceId: number | null = null
    let maxResults = 50

    // Lenient on purpose here — a value that is not an integer leaves the default in place
    const idText = getFlag(parsed, '--id', '--instance_id')
    if (idText !== undefined) {
      const id = tryParseInt32(idText)
      if (id !== undefined) instanceId = id
    }
    const maxText = getFlag(parsed, '--max', '--max_results')
    if (maxText !== undefined) {
      const max = tryParseInt32(maxText)
      if (max !== undefined) maxResults = max
    }

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(ctx, connection, 'find_references', {
        target_path: targetPath,
        target_instance_id: instanceId,
        max_results: maxResults,
      })
      if (response === null) return
      printResults(ctx, response)
    })
  },
}

function printResults(ctx: RunContext, frame: string): void {
  if (emitRawJson(ctx, frame)) return
  if (processResponse(ctx, frame)) return

  try {
    const root = JsonElement.parse(frame)
    // No result wrapper: the root itself carries the fields
    const wrapped = root.get('result')
    const result = wrapped.kind === 'object' ? wrapped : root

    let targetName = '?'
    let targetPath = '?'
    const target = result.get('target')
    if (target.kind === 'object') {
      targetName = stringProperty(target, 'name') ?? '?'
      targetPath = stringProperty(target, 'path') ?? '?'
    }

    ctx.out(`References to ${targetName} (${targetPath}):`)

    const truncated = result.get('truncated')
    if (truncated.kind !== 'undefined' && truncated.getBoolean()) {
      ctx.out('  (results truncated, try --max-results=N to see more)')
    }

    const references = result.get('references')
    if (references.kind === 'array') {
      for (const entry of references.items()) {
        let sourcePath = '?'
        const source = entry.get('source')
        if (source.kind === 'object') sourcePath = stringProperty(source, 'path') ?? '?'

        const component = stringProperty(entry, 'component') ?? '?'
        const property = stringProperty(entry, 'property') ?? '?'
        const matchedType = stringProperty(entry, 'matched_type') ?? '?'

        ctx.out(`  ${component} on ${sourcePath}`)
        ctx.out(`    → ${property} (${matchedType})`)
      }
    }

    const count = intPropertyOrZero(result, 'count')
    ctx.out('')
    ctx.out(`Found ${count} reference(s).`)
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
