/** `execute_code` — run UCMD code passed inline, and the code exchange the stdin
 * form shares with it.
 *
 * Three ways to hand the code over: `--code`, a bare positional, or `--code-b64`
 * (base64 survives every shell: multi-line, quotes, Unicode). For more than a few
 * dozen lines a .ucmd file and execute_script are the better call — a retry
 * re-sends only the path, not the whole code. */

import { getFlag, parseFlags } from '../args.ts'
import { writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { isDotNetWhiteSpace } from '../dotnetText.ts'
import type { UnityCommand } from './index.ts'
import { printScriptResult } from './scriptResult.ts'
import { isFilled, jsonObject, jsonString, parseScriptArgs, parseTimeoutFlagMs, sendToUnity } from './shared.ts'

export const executeCodeCommand: UnityCommand = {
  validate: (params) => params.length >= 1,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, {
      known: ['--code', '--code-b64', '--code_b64', '--context', '--context_object_path', '--args', '--args-file', '--args_file', '--timeout'],
      ignoreCase: true,
    })
    if (parsed === undefined) return

    let code = getFlag(parsed, '--code') ?? null
    const codeB64 = getFlag(parsed, '--code-b64', '--code_b64') ?? null
    // A bare positional is inline code too
    if (code === null && parsed.positionals.length > 0) code = parsed.positionals[0]!

    const contextPath = getFlag(parsed, '--context', '--context_object_path') ?? null
    const argsFile = getFlag(parsed, '--args-file', '--args_file') ?? null
    const argsJson = getFlag(parsed, '--args') ?? null
    const timeoutMs = parseTimeoutFlagMs(ctx, getFlag(parsed, '--timeout'))
    if (timeoutMs < 0) return

    // --code-b64 wins over --code when both are given: it is the form that cannot be mangled
    if (codeB64 !== null) {
      const decoded = decodeBase64(codeB64)
      if (decoded === null) {
        writeError(
          ctx,
          'Invalid --code-b64 payload: The input is not a valid Base-64 string as it contains a non-base 64 character, '
          + 'more than two padding characters, or an illegal character among the padding characters.',
        )
        return
      }
      code = decoded
    }

    if (!isFilled(code)) {
      writeError(ctx, 'Missing code: pass --code, --code-b64, or a positional argument (or pipe to execute_stdin)')
      return
    }

    const scriptArgs = parseScriptArgs(ctx, argsFile, argsJson)
    if (!scriptArgs.ok) return
    await executeCode(ctx, code, contextPath, scriptArgs.args, timeoutMs)
  },
}

/** The `execute_code` exchange, for execute_code and execute_stdin alike. */
export async function executeCode(ctx: RunContext, code: string, contextPath: string | null, args: string | null, timeoutMs: number): Promise<void> {
  await runWithConnection(ctx, async (connection) => {
    const response = await sendToUnity(
      ctx,
      connection,
      'execute_code',
      jsonObject([['code', jsonString(code)], ['context_object_path', jsonString(contextPath)], ['args', args ?? 'null']]),
      timeoutMs,
    )
    if (response === null) return
    printScriptResult(ctx, response)
  })
}

const BASE64 = /^[A-Za-z0-9+/]*={0,2}$/

/** Convert.FromBase64String after its whitespace is cleaned away (line wraps and
 * spaces are what copy-paste leaves behind), decoded as UTF-8 — or null when the
 * payload is not base64: the length is not a multiple of four, or a padding
 * character stands anywhere but at the very end. */
export function decodeBase64(payload: string): string | null {
  let cleaned = ''
  for (const character of payload) {
    const code = character.codePointAt(0)!
    if (!isDotNetWhiteSpace(code)) cleaned += character
  }
  if (cleaned.length % 4 !== 0 || !BASE64.test(cleaned)) return null
  return Buffer.from(cleaned, 'base64').toString('utf8')
}
