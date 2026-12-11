/** The client-side logger (UnityUseCore's `Logger`), as far as it is visible:
 * `Logger.Error` prints to stderr — the error signal channel — and to the log
 * file; `Logger.Info` / `Logger.Debug` go to the file only. */

import type { RunContext } from './context.ts'

const LOG_PREFIX = '[UnityUse]'

function stamp(): string {
  // [yyyy-MM-dd HH:mm:ss.fff] in local time, like the C# log
  const pad = (n: number, width = 2): string => String(n).padStart(width, '0')
  const now = new Date()
  return `[${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())} `
    + `${pad(now.getHours())}:${pad(now.getMinutes())}:${pad(now.getSeconds())}.${pad(now.getMilliseconds(), 3)}]`
}

/** Logger.Error: `[UnityUse] ERROR: <message>` on stderr, and the entry with a
 * stack trace in the log file. With `error` (the C# `Error(message, exception)`
 * form) the exception is named on a second stderr line, as there. Without it the
 * C# engine prints the exception's whole stack on stderr; this engine keeps
 * stderr to the one line and puts the stack in the file. */
export function logError(ctx: RunContext, message: string, error?: unknown): void {
  ctx.err(`${LOG_PREFIX} ERROR: ${message}`)
  const cause = error === undefined ? new Error() : error
  const exception = error === undefined ? '' : `Exception: ${describe(error)}\n`
  if (error !== undefined) ctx.err(`${LOG_PREFIX} Exception: ${describe(error)}`)
  ctx.log.fileLog(`${stamp()} [ERROR] ${message}\n${exception}StackTrace:\n${cause instanceof Error ? cause.stack ?? '' : ''}`)
}

function describe(error: unknown): string {
  return error instanceof Error ? `${error.name}: ${error.message}` : String(error)
}

/** Logger.Debug: file only, and only with UNITYUSE_DEBUG=1. */
export function logDebug(ctx: RunContext, message: string): void {
  ctx.log.trace(message)
}

/** Logger.Info: file only. */
export function logInfo(ctx: RunContext, message: string): void {
  ctx.log.fileLog(`${stamp()} [INFO] ${message}`)
}
