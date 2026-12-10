/** Env-configured client-side file logging — same contract as the C# clients
 * (`Logger.ConfigureFromEnv` in UnityUseCore):
 *
 * - `UNITYUSE_LOG_FILE` — unset/empty: no file (default); `1`/`true`:
 *   `$TMPDIR/<name>.log`; any other value: used as the file path.
 * - `UNITYUSE_DEBUG=1` — additionally emit DEBUG-level wire traces.
 *
 * Files over 5 MB rotate to `.old` at startup, mirroring the C# side. Every
 * name deliberately avoids the `unity_use_` prefix: that namespace belongs
 * to pipe enumeration, and a stray plain file matching the glob surfaces as
 * a phantom editor instance in `scan` (2026-10-21).
 *
 * Lives in `src/node/` (not `core/`) because it touches Node fs/os — the
 * boundary test keeps `core/` runtime-free.
 */

import { appendFileSync, existsSync, renameSync, statSync, unlinkSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

const DEBUG = process.env.UNITYUSE_DEBUG === '1'

function resolveLogFile(name: string): string | undefined {
  const setting = process.env.UNITYUSE_LOG_FILE
  if (setting === undefined || setting === '') return undefined
  if (setting === '1' || setting.toLowerCase() === 'true') return join(tmpdir(), `${name}.log`)
  return setting
}

export interface FileLog {
  /** Append one line to the env-configured log file; no-op unless
   * `UNITYUSE_LOG_FILE` is set. Write errors are swallowed — logging must
   * never take a tool call down. */
  fileLog(line: string): void
  /** Wire-level trace line; emitted only when `UNITYUSE_DEBUG=1`. */
  trace(line: string): void
}

/** One client's file log, named after it (`unity-use-cli`, `unity-use-dsh`).
 * The environment is read once, here — mirroring the C# `ConfigureFromEnv`. */
export function createFileLog(name: string): FileLog {
  const logFile = resolveLogFile(name)

  if (logFile !== undefined) {
    try {
      if (existsSync(logFile) && statSync(logFile).size > 5 * 1024 * 1024) {
        try {
          unlinkSync(`${logFile}.old`)
        } catch { /* no previous rotation */ }
        renameSync(logFile, `${logFile}.old`)
      }
    } catch { /* rotation is best-effort; keep appending to the original */ }
  }

  const fileLog = (line: string): void => {
    if (logFile === undefined) return
    try {
      appendFileSync(logFile, `${new Date().toISOString()} ${line}\n`)
    } catch { /* ignore */ }
  }
  return {
    fileLog,
    trace: (line) => {
      if (DEBUG) fileLog(`[DEBUG] ${line}`)
    },
  }
}

// This module's original consumer: the DSH plugin's logger, created at import
// exactly as before the factory existed.
const dsh = createFileLog('unity-use-dsh')

export const fileLog = dsh.fileLog

export const trace = dsh.trace
