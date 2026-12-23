/** NU-190: the no-instances triage — seam behavior and wording parity with the
 * C# engine (scan goldens lock the exact strings on both engines; these pin the
 * pure halves the pair/auto-pair paths reuse where goldens cannot reach). */

import test from 'node:test'
import assert from 'node:assert/strict'
import type { RunContext } from '../src/context.ts'
import { isUnityRunning, noInstancesMessage } from '../src/connection/unityPresence.ts'

const ctxWith = (value: string | undefined) =>
  ({ env: value === undefined ? {} : { UNITYUSE_TEST_UNITY_RUNNING: value } }) as unknown as RunContext

test('unity presence seam pins the probe', () => {
  assert.equal(isUnityRunning(ctxWith('0')), false)
  assert.equal(isUnityRunning(ctxWith('1')), true)
  // absent -> the real probe; both outcomes are legal, only the type is fixed
  assert.equal(typeof isUnityRunning(ctxWith(undefined)), 'boolean')
})

test('no-instances message keeps the old text when the editor is off', () => {
  assert.equal(
    noInstancesMessage(false),
    'No Unity instances found. Make sure Unity Editor is running.',
  )
})

test('no-instances message points at the package install when the editor is on', () => {
  const text = noInstancesMessage(true)
  assert.ok(text.startsWith('Unity Editor is running, but no UnityUse pipe was found'), text)
  assert.ok(text.includes('probably not installed'), text)
  assert.ok(text.includes('https://github.com/Barbarbarbarian/UnityUse#getting-started'), text)
  assert.ok(text.includes('reopen/reload the project'), text)
})
