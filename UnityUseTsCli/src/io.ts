/** The two output channels of one run. `main.ts` wires them to the process
 * streams; tests capture them.
 *
 * The split is the contract agents rely on: stdout carries data only (a pipe into
 * `jq` or `wc` is never poisoned), everything conversational goes to stderr —
 * connection announcements, the `_reminder` line, errors.
 */

/**
 * Console colors the C# CLI sets through `Console.ForegroundColor`. A sink that
 * cannot color (a redirected stream, a test buffer) prints the line unchanged,
 * which is also exactly what the C# engine writes when its output is captured.
 */
export type Style = 'red' | 'dim' | 'yellow'

export interface CliIo {
  /** One line to the data channel (stdout). The newline is the sink's. */
  out(line: string, style?: Style): void
  /** Text to the data channel exactly as given, newline or none — Console.Write
   * (the documentation commands print their files as they are). */
  write(text: string): void
  /** One line to the diagnostics channel (stderr). The newline is the sink's. */
  err(line: string, style?: Style): void
}
