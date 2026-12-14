/** Parity with the C# engine: every golden case replayed through `run()` must
 * print what was recorded, exit the same way, send Unity the same requests and
 * save the same pairing.
 *
 * The recorded side is UnityUse.exe (see record-golden.ts); this side runs the
 * real interpreter in-process with captured streams, against the same kind of
 * scripted instances the recording was made with. */

import assert from 'node:assert/strict'
import { readdirSync, readFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { join } from 'node:path'
import { test } from 'node:test'
import { CLOSED_STDIN } from '../src/context.ts'
import type { CliIo } from '../src/io.ts'
import { run } from '../src/run.ts'
import { GOLDEN_CASES } from './golden-cases.ts'
import { buildRecord, cleanEnv, firstDivergence, GOLDEN_DIR, onlyCases, setupCase, teardownCase } from './golden.ts'
import type { GoldenRecord } from './golden.ts'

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
      write: (text) => {
        stdout += text
      },
      err: (line) => {
        stderr += `${line}\n`
      },
    },
    stdout: () => stdout,
    stderr: () => stderr,
  }
}

/** One assertion per field of the record, so a mismatch names what differs. */
function compareRecords(expected: GoldenRecord, actual: GoldenRecord): void {
  assert.equal(actual.stdout, expected.stdout, `stdout differs from the C# engine — ${firstDivergence(expected.stdout, actual.stdout)}`)
  assert.equal(actual.stderr, expected.stderr, `stderr differs from the C# engine — ${firstDivergence(expected.stderr, actual.stderr)}`)
  assert.equal(actual.exitCode, expected.exitCode, 'exit code differs from the C# engine')
  assert.deepEqual(actual.requests, expected.requests, 'what was sent to Unity differs from the C# engine')
  assert.equal(actual.saved, expected.saved, '.unityuse/connection differs from the one the C# engine saved')
}

test('every golden case has a recorded file, and no recorded file is orphaned', () => {
  const expected = GOLDEN_CASES.map((goldenCase) => goldenCase.id).sort()
  assert.deepEqual([...recorded.keys()].sort(), expected)
})

test('every golden case id is unique', () => {
  const ids = GOLDEN_CASES.map((goldenCase) => goldenCase.id)
  assert.equal(new Set(ids).size, ids.length)
})

test('no golden carries anything of the machine it was recorded on', () => {
  // Recordings are taken on a developer machine, with real Editors running next
  // to the scripted ones. Whatever leaked from there into a golden would make the
  // replay fail on a clean runner — or pass there and differ on the next machine.
  const home = homedir()
  for (const [id, record] of recorded) {
    const text = JSON.stringify(record)
    assert.equal(text.includes('unityuse-golden-'), false, `${id}: the run directory leaked — it is <CWD> and <PROJECT:name> in a golden`)
    assert.equal(text.includes(home), false, `${id}: the user profile directory leaked`)
    assert.doesNotMatch(text, /[A-Za-z]:\\+Users\\/, `${id}: a Windows profile path leaked`)
    assert.doesNotMatch(text, /\/home\/[^/\s"]+\//, `${id}: a Linux home directory leaked`)
  }
})

// A case waits for real timeouts (a silent instance, a grace window) — but never
// forever: a wait that never ends must fail its test, not hang the suite.
const CASE_TIMEOUT_MS = 120_000

for (const goldenCase of onlyCases(GOLDEN_CASES)) {
  test(`golden: ${goldenCase.id}`, { timeout: CASE_TIMEOUT_MS }, async () => {
    const expected = recorded.get(goldenCase.id)
    assert.ok(expected !== undefined, 'recorded output missing — run tests/record-golden.ts <UnityUse.exe>')
    const rig = await setupCase(goldenCase)
    const captured = capture()
    try {
      const stdin = rig.stdin
      const exitCode = await run(rig.argv, captured.io, {
        cwd: rig.dir,
        env: cleanEnv(goldenCase.env),
        log: { fileLog: () => {}, trace: () => {} },
        stdin: stdin === null ? CLOSED_STDIN : { redirected: true, readAll: async () => stdin },
      })
      compareRecords(expected, buildRecord(rig, { status: exitCode, stdout: captured.stdout(), stderr: captured.stderr() }))
    } finally {
      await teardownCase(rig)
    }
  })
}
