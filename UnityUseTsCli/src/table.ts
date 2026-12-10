/** The CLI surface as a frozen contract.
 *
 * Names, aliases, descriptions, usages and the exit-code table are read from
 * tools/cli-help-baseline.json — the file that also locks the C# engine's
 * `help --json` (tools/CliHelpManifestTests.cs). The TypeScript CLI therefore
 * prints the same `help` as UnityUse.exe by construction; a change to the C#
 * surface reaches this engine the moment the baseline is re-shot.
 *
 * What a command DOES is not in that file: each implementation lives in
 * `commands/` and registers itself under its table name (see commands/index.ts).
 */

import cliHelpBaseline from '../../tools/cli-help-baseline.json' with { type: 'json' }

export interface CommandMeta {
  readonly name: string
  readonly alias: string | null
  readonly description: string
  readonly usage: string
}

export interface ExitCodeRow {
  readonly code: number
  readonly name: string
  /** Error type the code maps for; null for the two signal codes. */
  readonly type: string | null
  readonly retry: boolean
  readonly meaning: string
}

export const PRODUCT_NAME = 'UnityUse'

/** Every command in registration order — the order `help` lists them. */
export const COMMAND_TABLE: readonly CommandMeta[] = cliHelpBaseline.commands

export const EXIT_CODE_TABLE: readonly ExitCodeRow[] = cliHelpBaseline.exit_codes

/** Table row of a command by its primary name. Throws for a name that is not
 * in the frozen surface: a command the C# engine does not have cannot exist here. */
export function commandMeta(name: string): CommandMeta {
  const meta = COMMAND_TABLE.find((row) => row.name === name)
  if (meta === undefined) {
    throw new Error(`'${name}' is not in the frozen CLI surface (tools/cli-help-baseline.json)`)
  }
  return meta
}
