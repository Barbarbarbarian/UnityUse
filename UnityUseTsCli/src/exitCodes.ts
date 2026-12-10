/** Typed exit codes: code = f(error.type), the contract scripts and agents branch on.
 *
 * The five typed codes and their retry guidance come from the shared library
 * (which mirrors UnityUseCore's ExitCodeMap); the two signal codes follow the
 * POSIX 128+N convention. Published codes never change meaning and are never
 * renumbered — new ones continue from 6.
 */

import { EXIT_CODES, RETRYABLE_TYPES } from '../../UnityUseTsCore/src/core/envelope.ts'
import { EXIT_CODE_TABLE } from './table.ts'

export const EXIT_SUCCESS = 0
export const EXIT_UNITY = EXIT_CODES.unity
/** Ctrl+C (SIGINT). */
export const EXIT_INTERRUPTED = 130
/** SIGTERM — Unix only; Windows `taskkill /F` (TerminateProcess) gives no code. */
export const EXIT_TERMINATED = 143

/** error.type → exit code. An unknown type lands on 1, next to a Unity-side
 * failure — never silently on 0. */
export function mapExitCode(type: string): number {
  const typed = EXIT_CODES as Readonly<Record<string, number>>
  return typed[type] ?? EXIT_UNITY
}

/** Code-level retry guidance: connection/timeout can clear after the environment
 * recovers; everything else needs a changed input first. */
export function isRetryable(type: string): boolean {
  return (RETRYABLE_TYPES as ReadonlySet<string>).has(type)
}

/** The exit-code section of text `help`, laid out row by row from the frozen table. */
export function exitCodeHelpTable(): string {
  const rows = EXIT_CODE_TABLE.map(
    (row) => `  ${String(row.code).padStart(3)}  ${row.name.padEnd(12)}retry:${row.retry ? 'yes' : 'no '}  ${row.meaning}`,
  )
  return ['Exit codes (branch on the exit code first, then on error.type in the --json envelope):', ...rows].join('\n')
}
