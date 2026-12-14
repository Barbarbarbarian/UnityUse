/** Bundle smoke test: every golden case replayed through the BUILT bundle in a real
 * child process, the way a skill runs it — and the documentation commands with it,
 * whose files a bundle reads from references/ next to it (tests/docSections.ts):
 *
 *   pnpm run build && node tests/smoke-bundle.ts [path-to-a-node-binary]
 *
 * golden.test.ts exercises `run()` in-process; this one additionally covers what
 * only exists in a process — main.ts's stream wiring, flushing before exit, the
 * process exit code, the stamped version. Pass another Node binary (18.x, the oldest
 * supported) to prove the bundle needs nothing newer; `bun dist/UnityUse.mjs` works
 * too (pass the path to bun).
 */

import { existsSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { docPrintingProblems } from './docSections.ts'
import { GOLDEN_CASES } from './golden-cases.ts'
import { buildRecord, cleanEnv, firstDivergence, GOLDEN_DIR, onlyCases, runProcess, setupCase, teardownCase } from './golden.ts'
import type { GoldenRecord } from './golden.ts'

const packageRoot = join(import.meta.dirname, '..')
const bundle = join(packageRoot, 'dist', 'UnityUse.mjs')
if (!existsSync(bundle)) {
  console.error(`bundle not found: ${bundle} — run: pnpm run build`)
  process.exit(2)
}
const engine: readonly string[] = [process.argv[2] ?? process.execPath, bundle]

function load(id: string): GoldenRecord {
  return JSON.parse(readFileSync(join(GOLDEN_DIR, `${id}.json`), 'utf-8')) as GoldenRecord
}

/** Reports instead of throwing: every case runs, and the failures are all listed. */
function problemsOf(expected: GoldenRecord, actual: GoldenRecord): string[] {
  const problems: string[] = []
  if (actual.stdout !== expected.stdout) problems.push(`stdout — ${firstDivergence(expected.stdout, actual.stdout)}`)
  if (actual.stderr !== expected.stderr) problems.push(`stderr — ${firstDivergence(expected.stderr, actual.stderr)}`)
  if (actual.exitCode !== expected.exitCode) problems.push(`exit code: C# ${expected.exitCode}, bundle ${actual.exitCode}`)
  if (JSON.stringify(actual.requests) !== JSON.stringify(expected.requests)) {
    problems.push(`the requests sent to Unity differ from the C# engine's — C# ${JSON.stringify(expected.requests)}, bundle ${JSON.stringify(actual.requests)}`)
  }
  if (actual.saved !== expected.saved) {
    problems.push(`.unityuse/connection differs: C# ${JSON.stringify(expected.saved)}, bundle ${JSON.stringify(actual.saved)}`)
  }
  return problems
}

let failures = 0
let passed = 0
for (const goldenCase of onlyCases(GOLDEN_CASES)) {
  const rig = await setupCase(goldenCase)
  try {
    const problems = problemsOf(load(goldenCase.id), buildRecord(rig, await runProcess([...engine, ...rig.argv], rig.dir, cleanEnv(goldenCase.env), rig.stdin)))
    if (problems.length > 0) {
      failures++
      console.log(`FAIL ${goldenCase.id}\n  ${problems.join('\n  ')}`)
    } else {
      passed++
    }
  } finally {
    await teardownCase(rig)
  }
}

// The stamped identity: the bundle must report the package version, never the source placeholder.
{
  const packageVersion: string = JSON.parse(readFileSync(join(packageRoot, 'package.json'), 'utf-8')).version
  const rig = await setupCase({ id: 'stamped-version', argv: ['--json', 'version'] })
  try {
    const outcome = await runProcess([...engine, ...rig.argv], rig.dir, cleanEnv())
    const reported = JSON.parse(outcome.stdout) as { cli_version: string; build: string }
    const stamped =
      reported.cli_version === packageVersion &&
      reported.build.startsWith(`${packageVersion}+`) &&
      reported.build.endsWith('.ts') &&
      outcome.status === 0
    if (stamped) {
      passed++
    } else {
      failures++
      console.log(`FAIL stamped version: bundle reports ${JSON.stringify(reported)} (exit ${outcome.status}), package.json says ${packageVersion}`)
    }
  } finally {
    await teardownCase(rig)
  }
}

// The documentation: in a bundle the files live in references/ next to it, not in
// the repository — the one path that exists only here (tests/docSections.ts).
{
  const problems = await docPrintingProblems(async (argv) => {
    const rig = await setupCase({ id: 'documentation', argv })
    try {
      return await runProcess([...engine, ...argv], rig.dir, cleanEnv())
    } finally {
      await teardownCase(rig)
    }
  })
  if (problems.length === 0) {
    passed++
  } else {
    failures++
    console.log(`FAIL the documentation\n  ${problems.join('\n  ')}`)
  }
}

console.log(`bundle smoke: ${passed} passed, ${failures} failed`)
process.exit(failures === 0 ? 0 : 1)
