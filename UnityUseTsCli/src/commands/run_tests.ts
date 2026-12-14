/** `run_tests` — run the project's EditMode NUnit tests; the answer is a task stub,
 * the outcome lands in the log ("run_tests finished …"). Test failures still
 * complete the task; only a compile / staleness / start failure terminates it. */

import { getBoolFlag, getFlag, parseFlags } from '../args.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import type { UnityCommand } from './index.ts'
import { jsonObject, jsonString, printTestTaskStub, sendToUnity } from './shared.ts'

export const runTestsCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, {
      known: ['--assembly', '--fixture', '--test', '--category', '--include-tool-tests', '--force'],
      bool: ['--include-tool-tests', '--force'],
      ignoreCase: true,
    })
    if (parsed === undefined) return

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(
        ctx,
        connection,
        'run_tests',
        jsonObject([
          // EditMode only: PlayMode loses its callbacks to the domain reload
          ['test_mode', jsonString('edit')],
          ['assembly_name', jsonString(getFlag(parsed, '--assembly') ?? null)],
          ['fixture_name', jsonString(getFlag(parsed, '--fixture') ?? null)],
          ['test_name', jsonString(getFlag(parsed, '--test') ?? null)],
          ['category_name', jsonString(getFlag(parsed, '--category') ?? null)],
          ['include_tool_tests', String(getBoolFlag(ctx, parsed, '--include-tool-tests'))],
          ['force', String(getBoolFlag(ctx, parsed, '--force'))],
        ]),
      )
      if (response === null) return
      printTestTaskStub(ctx, response)
    })
  },
}
