/** Bundle smoke test: every golden case replayed through the BUILT bundle in a real
 * child process, the way a skill runs it:
 *
 *   pnpm run build && node tests/smoke-bundle.ts [path-to-a-node-binary]
 *
 * golden.test.ts exercises `run()` in-process; this one additionally covers what
 * only exists in a process — main.ts's stream wiring, flushing before exit, the
 * process exit code, the stamped version. Pass another Node binary (18.x, the oldest
 * supported) to prove the bundle needs nothing newer; `bun dist/UnityUse.mjs` works too.
 */

import { spawnSync } from 'node:child_process'
import { existsSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { GOLDEN_CASES } from './golden-cases.ts'
import { cleanEnv, firstDivergence, GOLDEN_DIR, makeRunDir, recordWith, removeRunDir } from './golden.ts'
import type { GoldenRecord } from './golden.ts'

const packageRoot = join(import.meta.dirname, '..')
const bundle = join(packageRoot, 'dist', 'UnityUse.mjs')
if (!existsSync(bundle)) {
  console.error(`bundle not found: ${bundle} — run: pnpm run build`)
  process.exit(2)
}
const engine = [process.argv[2] ?? process.execPath, bundle]

let failures = 0
let passed = 0
for (const goldenCase of GOLDEN_CASES) {
  const expected = JSON.parse(readFileSync(join(GOLDEN_DIR, `${goldenCase.id}.json`), 'utf-8')) as GoldenRecord
  const dir = makeRunDir(goldenCase.files)
  try {
    const actual = recordWith(engine, goldenCase, dir)
    const problems: string[] = []
    if (actual.stdout !== expected.stdout) problems.push(`stdout — ${firstDivergence(expected.stdout, actual.stdout)}`)
    if (actual.stderr !== expected.stderr) problems.push(`stderr — ${firstDivergence(expected.stderr, actual.stderr)}`)
    if (actual.exitCode !== expected.exitCode) problems.push(`exit code: C# ${expected.exitCode}, bundle ${actual.exitCode}`)
    if (problems.length > 0) {
      failures++
      console.log(`FAIL ${goldenCase.id}\n  ${problems.join('\n  ')}`)
    } else {
      passed++
    }
  } finally {
    removeRunDir(dir)
  }
}

// The stamped identity: the bundle must report the package version, never the source placeholder.
const packageVersion: string = JSON.parse(readFileSync(join(packageRoot, 'package.json'), 'utf-8')).version
const dir = makeRunDir(undefined)
try {
  const run = spawnSync(engine[0]!, [...engine.slice(1), '--json', 'version'], { cwd: dir, env: cleanEnv(), encoding: 'utf-8' })
  const reported = JSON.parse(run.stdout) as { cli_version: string; build: string }
  const stamped =
    reported.cli_version === packageVersion &&
    reported.build.startsWith(`${packageVersion}+`) &&
    reported.build.endsWith('.ts') &&
    run.status === 0
  if (stamped) {
    passed++
  } else {
    failures++
    console.log(`FAIL stamped version: bundle reports ${JSON.stringify(reported)} (exit ${run.status}), package.json says ${packageVersion}`)
  }
} finally {
  removeRunDir(dir)
}

console.log(`bundle smoke: ${passed} passed, ${failures} failed`)
process.exit(failures === 0 ? 0 : 1)
