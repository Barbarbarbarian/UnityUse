/** `execute_script` (alias `exec`) — run a .ucmd script file on the Unity side. */

import { getBoolFlag, getFlag, parseFlags } from '../args.ts'
import { writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import type { UnityCommand } from './index.ts'
import { printScriptResult } from './scriptResult.ts'
import { isFilled, jsonObject, jsonString, parseScriptArgs, parseTimeoutFlagMs, sendToUnity } from './shared.ts'

export const executeScriptCommand: UnityCommand = {
  validate: (params) => params.length >= 1,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, {
      known: ['--context', '--context_object_path', '--args', '--args-file', '--args_file', '--delete-on-success', '--delete_on_success', '--timeout'],
      bool: ['--delete-on-success', '--delete_on_success'],
      ignoreCase: true,
    })
    if (parsed === undefined) return

    if (parsed.positionals.length === 0) {
      writeError(ctx, 'Missing required parameter: <script_path>')
      return
    }
    const scriptPath = parsed.positionals[0]!
    const contextPath = getFlag(parsed, '--context', '--context_object_path') ?? null
    const argsFile = getFlag(parsed, '--args-file', '--args_file') ?? null
    const argsJson = getFlag(parsed, '--args') ?? null
    const deleteOnSuccess = getBoolFlag(ctx, parsed, '--delete-on-success', '--delete_on_success')
    const timeoutMs = parseTimeoutFlagMs(ctx, getFlag(parsed, '--timeout'))
    if (timeoutMs < 0) return

    // --args-file wins over --args: its JSON never passes through the command line,
    // where backslashes before quotes are eaten
    const scriptArgs = parseScriptArgs(ctx, argsFile, argsJson)
    if (!scriptArgs.ok) return

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(
        ctx,
        connection,
        'execute_script',
        jsonObject([
          ['script_path', jsonString(scriptPath)],
          ['context_object_path', jsonString(contextPath)],
          ['args', scriptArgs.args ?? 'null'],
          ['delete_on_success', String(deleteOnSuccess)],
        ]),
        timeoutMs,
      )
      if (response === null) return
      printScriptResult(ctx, response)
    })
  },
}
