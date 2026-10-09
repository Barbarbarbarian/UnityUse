/** Cordis plugin: NovaUnityUse tools for the DeepSeek Harness.
 *
 * Thin shell over `src/core/`: every tool is a stateless UnityUse request
 * (connect → send → receive → close), same contract as the CLI. No protocol
 * logic lives here; no DSH types live in `core/`.
 *
 * Install: `dsh plugin --profile <name> add <path-to-this-directory>`
 * (requires pnpm; the profile then lists this package in `dsh.profile.bundles`).
 */

import { readFileSync } from 'node:fs'
import { isAbsolute, join } from 'node:path'
import type { Context } from '@deepseek-ai/cordis'
import type { ToolExecution } from '@deepseek-ai/dsh-tools'
import { defineTool } from '@deepseek-ai/dsh-tools'
import type { JsonValue } from '@deepseek-ai/dsh-util-values'
import { requestCommand, requestWith } from '../core/client.ts'
import { UnityUseError } from '../core/envelope.ts'
import type { ConnectionTarget, ConnectionFile } from '../core/connection.ts'
import { parseConnectionFile, toTarget, editorPipeForProject } from '../core/connection.ts'
import { NetTransport } from '../node/transport.ts'

export const name = 'novaunity-dsh-plugin'
export const inject = ['tools']

/** Resolve the Unity target for a tool call: explicit `project` param, else
 * `.unityuse/connection` under the calling session's workspace (host process
 * cwd only as a last resort — the server launch directory is not the user's), else a structured error. */
function resolveTarget(project: string | undefined, exec: ToolExecution): ConnectionTarget {
  if (project !== undefined && project !== '') return editorPipeForProject(project)
  const base = exec.agent?.session.header.cwd
  const candidates = base !== undefined && isAbsolute(base)
    ? [join(base, '.unityuse/connection'), '.unityuse/connection']
    : ['.unityuse/connection']
  let file: ConnectionFile | undefined
  let lastError: unknown
  for (const candidate of candidates) {
    try {
      file = parseConnectionFile(readFileSync(candidate, 'utf-8'))
      lastError = undefined
    } catch (error) {
      file = undefined
      lastError = error
    }
    if (file !== undefined) break
  }
  const target = file === undefined ? undefined : toTarget(file)
  if (target === undefined) {
    const detail = lastError instanceof Error ? ` [last error: ${String(lastError)}; base=${base ?? 'none'}; cwd=${process.cwd()}]` : ''
    throw new UnityUseError(
      'cli',
      'no Unity target: pass "project", or create .unityuse/connection in the working directory (see UnityUseCli docs)' + detail,
    )
  }
  return target
}

function json(value: unknown): JsonValue {
  return JSON.parse(JSON.stringify(value ?? null)) as JsonValue
}

export function apply(ctx: Context): void {
  ctx.tools.register(defineTool({
    name: 'unity_use_get_logs',
    description:
      'Read recent Unity Editor/Player console logs through NovaUnityUse. Optional level filter '
      + '(error|warning|info) and substring filter. Use this to inspect compile errors and script output.',
    parameters: {
      project: { type: 'string', description: 'Unity project name when no .unityuse/connection exists in cwd.' },
      level: { type: 'string', enum: ['error', 'warning', 'info'], description: 'Minimum log level filter.' },
      filter: { type: 'string', description: 'Substring the message must contain.' },
      count: { type: 'number', description: 'Maximum number of log entries to return.' },
    },
    output: { schema: { type: 'json' }, render: (_args, value) => [{ type: 'text', text: JSON.stringify(value, null, 2) }] },
    async execute(args, exec) {
      const target = resolveTarget(args.project, exec)
      const transport = new NetTransport()
      try {
        return json(await requestWith(transport, target, 'get_logs', {
          ...(args.level !== undefined ? { level: args.level } : {}),
          ...(args.filter !== undefined ? { filter: args.filter } : {}),
          ...(args.count !== undefined ? { count: args.count } : {}),
        }, { signal: exec.signal, timeoutMs: 15_000 }))
      } finally {
        transport.close()
      }
    },
  }))

  ctx.tools.register(defineTool({
    name: 'unity_use_execute_script',
    description:
      'Execute a UCMD script file in the connected Unity Editor/Player through NovaUnityUse. '
      + 'FILE-FORM ONLY on the Editor side: write the .ucmd file into the Unity project first '
      + '(with your own file tools), then pass its project-root-relative path as script_path '
      + '(auto-appends .ucmd; absolute paths must stay inside the project). Prefer '
      + 'delete_on_success:true for temp scripts. The response carries data.return_value and '
      + 'data.output (verified live 2026-10); also Debug.Log inside the script for the console trail.',
    parameters: {
      script_path: { type: 'string', required: true, description: 'Project-root-relative .ucmd path (or absolute inside the project).' },
      delete_on_success: { type: 'boolean', description: 'Delete the script file after successful execution (*.ucmd only).' },
      context_object_path: { type: 'string', description: 'Scene path of an object exposed to the script as context.' },
      project: { type: 'string', description: 'Unity project name when no .unityuse/connection exists in cwd.' },
    },
    output: { schema: { type: 'json' }, render: (_args, value) => [{ type: 'text', text: JSON.stringify(value, null, 2) }] },
    async execute(args, exec) {
      const target = resolveTarget(args.project, exec)
      const transport = new NetTransport()
      try {
        return json(await requestWith(transport, target, 'execute_script', {
          script_path: args.script_path,
          ...(args.delete_on_success !== undefined ? { delete_on_success: args.delete_on_success } : {}),
          ...(args.context_object_path !== undefined ? { context_object_path: args.context_object_path } : {}),
        }, { signal: exec.signal }))
      } finally {
        transport.close()
      }
    },
  }))

  ctx.tools.register(defineTool({
    name: 'unity_use_list_hierarchy',
    description: 'List the Unity scene hierarchy of the connected Editor/Player through NovaUnityUse.',
    parameters: {
      project: { type: 'string', description: 'Unity project name when no .unityuse/connection exists in cwd.' },
    },
    output: { schema: { type: 'json' }, render: (_args, value) => [{ type: 'text', text: JSON.stringify(value, null, 2) }] },
    async execute(args, exec) {
      const target = resolveTarget(args.project, exec)
      const transport = new NetTransport()
      try {
        return json(await requestCommand(transport, target, 'list_hierarchy', { signal: exec.signal }))
      } finally {
        transport.close()
      }
    },
  }))
}
