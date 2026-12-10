/** Parity with the C# engine: every golden case replayed through `run()` must
 * produce the recorded stdout, stderr and exit code.
 *
 * The recorded side is UnityUse.exe (see record-golden.ts); this side runs the
 * real interpreter in-process with captured streams. */

import assert from 'node:assert/strict'
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { test } from 'node:test'
import type { CliIo } from '../src/io.ts'
import { run } from '../src/run.ts'
import { GOLDEN_CASES } from './golden-cases.ts'
import type { GoldenRecord } from './golden.ts'
import { cleanEnv, firstDivergence, GOLDEN_DIR, makeRunDir, normalizeGolden, removeRunDir } from './golden.ts'

const recorded = new Map(
  readdirSync(GOLDEN_DIR)
    .filter((name) => name.endsWith('.json'))
    .map((name) => [name.slice(0, -5), JSON.parse(readFileSync(join(GOLDEN_DIR, name), 'utf-8')) as GoldenRecord]),
)

function capture(): { io: CliIo; stdout(): string; stderr(): string } {
  let stdout = ''
  let stderr = ''
  return {
    io: {
      out: (line) => {
        stdout += `${line}\n`
      },
      err: (line) => {
        stderr += `${line}\n`
      },
    },
    stdout: () => stdout,
    stderr: () => stderr,
  }
}

test('every golden case has a recorded file, and no recorded file is orphaned', () => {
  const expected = GOLDEN_CASES.map((goldenCase) => goldenCase.id).sort()
  assert.deepEqual([...recorded.keys()].sort(), expected)
})

for (const goldenCase of GOLDEN_CASES) {
  test(`golden: ${goldenCase.id}`, async () => {
    const expected = recorded.get(goldenCase.id)
    assert.ok(expected !== undefined, 'recorded output missing — run tests/record-golden.ts <UnityUse.exe>')
    const dir = makeRunDir(goldenCase.files)
    const captured = capture()
    try {
      const exitCode = await run(expected.argv, captured.io, {
        cwd: dir,
        env: cleanEnv(expected.env),
        log: { fileLog: () => {}, trace: () => {} },
      })
      const stdout = normalizeGolden(captured.stdout(), dir)
      const stderr = normalizeGolden(captured.stderr(), dir)
      assert.equal(stdout, expected.stdout, `stdout differs from the C# engine — ${firstDivergence(expected.stdout, stdout)}`)
      assert.equal(stderr, expected.stderr, `stderr differs from the C# engine — ${firstDivergence(expected.stderr, stderr)}`)
      assert.equal(exitCode, expected.exitCode, 'exit code differs from the C# engine')
    } finally {
      removeRunDir(dir)
    }
  })
}
