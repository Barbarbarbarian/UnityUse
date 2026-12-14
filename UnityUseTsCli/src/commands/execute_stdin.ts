/** `execute_stdin` — UCMD code read from stdin: the pipe form of execute_code.
 *
 * For a human debugging (`type probe.ucmd | UnityUse execute_stdin`) and for any
 * caller that wants to keep clear of command-line escaping altogether. It only
 * runs with piped stdin: on an interactive terminal it would wait for an EOF
 * that never comes. */

import { getFlag, parseFlags } from '../args.ts'
import { writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { isNullOrWhiteSpace } from '../dotnetText.ts'
import type { UnityCommand } from './index.ts'
import { executeCode } from './execute_code.ts'
import { parseScriptArgs, parseTimeoutFlagMs } from './shared.ts'

export const executeStdinCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, {
      known: ['--context', '--context_object_path', '--args', '--args-file', '--args_file', '--timeout'],
      ignoreCase: true,
    })
    if (parsed === undefined) return

    if (!ctx.stdin.redirected) {
      writeError(
        ctx,
        "execute_stdin reads piped stdin, but stdin is an interactive terminal. "
          + "Pipe the code instead (e.g. 'Get-Content -Raw code.ucmd | unity_use execute_stdin') "
          + "or use 'execute_code --code-b64'.",
      )
      return
    }

    const code = await ctx.stdin.readAll()
    if (isNullOrWhiteSpace(code)) {
      writeError(ctx, 'stdin was empty — nothing to execute')
      return
    }

    const contextPath = getFlag(parsed, '--context', '--context_object_path') ?? null
    const argsFile = getFlag(parsed, '--args-file', '--args_file') ?? null
    const argsJson = getFlag(parsed, '--args') ?? null
    const timeoutMs = parseTimeoutFlagMs(ctx, getFlag(parsed, '--timeout'))
    if (timeoutMs < 0) return

    const scriptArgs = parseScriptArgs(ctx, argsFile, argsJson)
    if (!scriptArgs.ok) return
    await executeCode(ctx, code, contextPath, scriptArgs.args, timeoutMs)
  },
}
