/** Re-shoots what this engine takes from the C# engine:
 *
 *   node tests/record-golden.ts <path-to-UnityUse.exe>      (relative to the current directory)
 *
 *  - tests/golden/<id>.json — what UnityUse.exe printed, how it exited, what it
 *    sent to Unity and what it saved, for every golden-cases.ts case, each in a
 *    fresh directory against that case's scripted instances
 *  - src/command-details.json — the long text `help <command>` prints for each
 *    command of the frozen surface
 *
 * It also holds the C# engine to the documentation files (tests/docSections.ts):
 * their text is no golden, but every recording checks that it prints each chapter
 * as it is — the recording fails otherwise.
 *
 * Run it after the C# CLI's behavior or help text changes, review the resulting
 * git diff like any other contract change, and commit both together. Never
 * hand-edit the outputs.
 */

import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { join, resolve } from 'node:path'
import { COMMAND_TABLE } from '../src/table.ts'
import { docPrintingProblems } from './docSections.ts'
import { GOLDEN_CASES } from './golden-cases.ts'
import type { GoldenCase } from './golden-cases.ts'
import { buildRecord, cleanEnv, GOLDEN_DIR, onlyCases, runProcess, setupCase, teardownCase } from './golden.ts'

// Absolute: each case runs with a temp directory as its cwd, so a relative engine
// path (the way CI passes it, from the repo root) would resolve against that directory.
const engineArgument = process.argv[2]
if (engineArgument === undefined) {
  console.error('usage: node tests/record-golden.ts <path-to-UnityUse.exe> [--only id1,id2]')
  process.exit(2)
}
const engine = resolve(engineArgument)
if (!existsSync(engine)) {
  console.error(`engine not found: ${engine}`)
  process.exit(2)
}

const onlyAt = process.argv.indexOf('--only')
const cases = onlyCases(GOLDEN_CASES, onlyAt === -1 ? undefined : process.argv[onlyAt + 1])

mkdirSync(GOLDEN_DIR, { recursive: true })
for (const goldenCase of cases) {
  const rig = await setupCase(goldenCase)
  try {
    const record = buildRecord(rig, await runProcess([engine, ...rig.argv], rig.dir, cleanEnv(goldenCase.env), rig.stdin))
    // The same machine-independence the replay's meta test asserts, checked where
    // the recording happens: a leak fails THIS run (and stays out of the commit),
    // instead of surfacing as a diff on the next CI re-record
    const text = JSON.stringify(record)
    const leak = text.includes('unityuse-golden-') ? 'the run directory leaked'
      : text.includes(homedir()) ? 'the user profile directory leaked'
        : /[A-Za-z]:\\+Users\\/.test(text) ? 'a Windows profile path leaked'
          : /\/home\/[^/\s"]+\//.test(text) ? 'a Linux home directory leaked'
            : null
    if (leak !== null) {
      console.error(`${goldenCase.id}: ${leak} — normalization missed it, see tests/golden.ts`)
      process.exit(1)
    }
    writeFileSync(join(GOLDEN_DIR, `${goldenCase.id}.json`), `${JSON.stringify(record, null, 2)}\n`)
  } finally {
    await teardownCase(rig)
  }
}
console.log(`recorded ${cases.length} golden cases -> tests/golden`)

// The long help is everything after the "Details:" header, minus Console.WriteLine's final newline.
// Taken raw (line endings aside): it is this engine's own text — there is nothing to normalize in it.
const details: Record<string, string> = {}
for (const { name } of COMMAND_TABLE) {
  const rig = await setupCase({ id: `help-details-${name}`, argv: ['help', name] } satisfies GoldenCase)
  try {
    const stdout = (await runProcess([engine, 'help', name], rig.dir, cleanEnv())).stdout.replace(/\r\n/g, '\n')
    const marker = 'Details:\n '
    const at = stdout.indexOf(marker)
    if (at >= 0) details[name] = stdout.slice(at + marker.length).replace(/\n$/, '')
  } finally {
    await teardownCase(rig)
  }
}
const detailsPath = join(import.meta.dirname, '..', 'src', 'command-details.json')
writeFileSync(detailsPath, `${JSON.stringify(details, null, 2)}\n`)
console.log(`extracted help details for ${Object.keys(details).length} of ${COMMAND_TABLE.length} commands -> src/command-details.json`)

// The documentation commands print the repository's files. Their text is not a
// golden (tests/docSections.ts says why), but the C# engine is held to the files
// on every recording: the day it stops printing a chapter as it is, this engine
// has to follow — so that is where the recording stops.
{
  const rig = await setupCase({ id: 'documentation', argv: [] } satisfies GoldenCase)
  try {
    const problems = await docPrintingProblems((argv) => runProcess([engine, ...argv], rig.dir, cleanEnv()))
    if (problems.length > 0) {
      console.error(`the C# engine does not print the documentation as the files stand:\n  ${problems.join('\n  ')}`)
      process.exit(1)
    }
  } finally {
    await teardownCase(rig)
  }
}
console.log('the documentation commands print Docs/Embedded as the files stand')
