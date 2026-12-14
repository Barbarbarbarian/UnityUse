/** `scan_tests` — have Unity list its NUnit tests; the answer is a task stub, the
 * tree lands in the log ("scan_test finished …"). */

import { getFlag, parseFlags } from '../args.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import type { UnityCommand } from './index.ts'
import { jsonObject, jsonString, printTestTaskStub, sendToUnity } from './shared.ts'

export const scanTestsCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, { known: ['--assembly', '--category', '--test-mode'], ignoreCase: true })
    if (parsed === undefined) return

    const testMode = getFlag(parsed, '--test-mode') ?? 'edit'
    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(
        ctx,
        connection,
        'scan_test',
        jsonObject([
          ['test_mode', jsonString(testMode)],
          ['assembly_name', jsonString(getFlag(parsed, '--assembly') ?? null)],
          ['category_name', jsonString(getFlag(parsed, '--category') ?? null)],
        ]),
      )
      if (response === null) return
      printTestTaskStub(ctx, response)
    })
  },
}
