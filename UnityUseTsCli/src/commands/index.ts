/** The Unity-facing commands, each keyed by its primary name in the frozen table.
 *
 * An entry supplies only what the table and the help-text extract do not: the arity
 * check and the behavior. Everything a consumer READS about a command — name, alias,
 * description, usage (tools/cli-help-baseline.json) and the long `help` text
 * (src/command-details.json) — comes from the C# engine, so `help` cannot drift.
 */

import type { Command } from '../interpreter.ts'
import { pairCommand } from './pair.ts'
import { scanCommand } from './scan.ts'

/** What an implementation adds to its table row. */
export type UnityCommand = Pick<Command, 'validate' | 'execute'>

export const UNITY_COMMANDS: Readonly<Record<string, UnityCommand>> = {
  scan: scanCommand,
  pair: pairCommand,
}
