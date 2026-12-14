/** Everything one run reads and writes besides its arguments — what the C# CLI
 * keeps in statics (`CliOptions.JsonMode`, `Environment.ExitCode`, `Console`,
 * `Environment`). Passing it explicitly is what makes `run()` testable in-process.
 */

import type { FileLog } from '../../UnityUseTsCore/src/node/log.ts'
import { EXIT_UNITY, isRetryable, mapExitCode } from './exitCodes.ts'
import { stringifyJson } from './jsonText.ts'
import type { CliIo } from './io.ts'

/** What `execute_stdin` reads — the C# CLI's `Console.In` and `Console.IsInputRedirected`. */
export interface StdinSource {
  /** False for an interactive terminal: a terminal never reaches EOF, so execute_stdin refuses one. */
  readonly redirected: boolean
  /** Everything stdin has, up to EOF. */
  readAll(): Promise<string>
}

/** Stdin with nothing on it — what a process sees whose stdin was not piped. */
export const CLOSED_STDIN: StdinSource = { redirected: true, readAll: async () => '' }

export interface RunContext extends CliIo {
  /** Global --json / --format=json / UNITYUSE_JSON=1, stripped before command parsing. */
  readonly jsonMode: boolean
  /** Working directory the run started in (`.unityuse/connection` and relative paths resolve against it). */
  readonly cwd: string
  readonly env: Readonly<Record<string, string | undefined>>
  /** Client-side file log (UNITYUSE_LOG_FILE); a no-op unless the environment turned it on. */
  readonly log: FileLog
  readonly stdin: StdinSource
  /** The exit code as it stands (Environment.ExitCode). writeError sets it; nothing resets it. */
  exitCode: number
}

/** Thrown where the C# CLI calls Environment.Exit / ExitCodes.ExitWithCurrentCode. */
export class ExitNow extends Error {
  readonly code: number

  constructor(code: number) {
    super('exit now')
    this.name = 'ExitNow'
    this.code = code
  }
}

/** The one error exit (ExitCodes.WriteError): sets the typed exit code, then the
 * --json stderr envelope — stdout stays the response document, so a consumer can
 * pipe it to jq unconditionally — or, in text mode, a red "Error:" line. */
export function writeError(ctx: RunContext, message: string, type: string = 'cli'): void {
  ctx.exitCode = mapExitCode(type)
  if (ctx.jsonMode) {
    ctx.err(
      stringifyJson({
        id: null,
        success: false,
        error: { message, type, exit_code: mapExitCode(type), retryable: isRetryable(type) },
        _reminder: null,
      }),
    )
    return
  }
  ctx.err(`Error: ${message}`, 'red')
}

/** End the run right here with the exit code set so far (falls back to 1 when none
 * was: better a wrong failure than a silent success). */
export function exitWithCurrentCode(ctx: RunContext): never {
  throw new ExitNow(ctx.exitCode !== 0 ? ctx.exitCode : EXIT_UNITY)
}
