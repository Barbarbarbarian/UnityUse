/** `scan` — which Unity instances are reachable, and are they alive. */

import { getBoolFlag, parseFlags } from '../args.ts'
import { scanPipesEnriched } from '../connection/manager.ts'
import { isRemote } from '../connection/types.ts'
import { isUnityRunning, noInstancesMessage } from '../connection/unityPresence.ts'
import type { UnityCommand } from './index.ts'
import { writeJson } from './shared.ts'

export const scanCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, {
      known: ['--include-lan', '--verbose'],
      bool: ['--include-lan', '--verbose'],
      ignoreCase: true,
    })
    if (parsed === undefined) return

    const query = parsed.positionals[0] ?? null
    const includeLan = getBoolFlag(ctx, parsed, '--include-lan')
    const verbose = getBoolFlag(ctx, parsed, '--verbose')

    // Enriched: each instance is pinged for project_path / unity_version / responding
    const pipes = await scanPipesEnriched(ctx, query, includeLan)

    if (ctx.jsonMode) {
      // The pipe is always present — scripted consumers need an addressable name.
      // project_path is what humans and agents go by, the pipe is what pair and
      // the connection accept; --verbose only governs TEXT output.
      writeJson(
        ctx,
        pipes.map((p) => ({
          pipe: p.name,
          project: p.projectName,
          project_path: p.projectPath,
          unity_version: p.unityVersion,
          is_editor: p.isEditor,
          responding: p.responding,
          is_remote: isRemote(p),
          host: p.host,
          port: p.port,
        })),
      )
      return
    }

    if (pipes.length === 0) {
      // NU-190: editor running with zero pipes != editor not running — triage the
      // message instead of sending the agent to loop on editor checks
      ctx.out(noInstancesMessage(isUnityRunning(ctx)))
      return
    }

    ctx.out(`Found ${pipes.length} Unity instance(s):`)
    for (const [i, p] of pipes.entries()) {
      ctx.out(
        `  ${i + 1}. ${p.projectName}`
        + (verbose ? `  [${p.name}]` : '')
        + (isRemote(p) ? ` (${p.host}:${p.port})` : '')
        + (p.responding === false ? '  [not responding]' : ''),
      )
      if (p.projectPath !== null) {
        let meta = p.projectPath
        if (p.unityVersion !== null) meta += `  Unity ${p.unityVersion}`
        if (p.isEditor === false) meta += '  [Runtime Player]'
        ctx.out(`     ${meta}`)
      }
    }
  },
}
