/** Envelope contract tests — fixtures encode the C# wire shapes from
 * UnityUseCore/CommandModels.cs. When the C# contract changes, change these
 * fixtures FIRST, then the code. */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { makeRequest, makeRequestWith, parseResponse, legacyErrorMessage, UnityUseError, type ErrorType } from '../src/core/envelope.ts'

test('makeRequestWith encodes parameters as an embedded JSON string', () => {
  const req = makeRequestWith('get_logs', { level: 'error', count: 5 })
  assert.equal(req.command, 'get_logs')
  assert.ok(req.id.length > 0)
  assert.deepEqual(JSON.parse(req.parameters_json!), { level: 'error', count: 5 })
})

test('wire keys are snake_case (server silently drops camelCase)', () => {
  // Contract-critical: UnityUseCore serializes with SnakeCaseLower — a
  // `parametersJson` key would be silently ignored and every command would
  // run with default parameters (diagnosed live 2026-10-08).
  const req = makeRequestWith('execute_script', { script: '1;' })
  const wire = JSON.parse(JSON.stringify(req)) as Record<string, unknown>
  assert.ok('parameters_json' in wire, 'wire must carry parameters_json')
  assert.ok(!('parametersJson' in wire), 'camelCase key must never reach the wire')
})

test('success response parses', () => {
  const wire = JSON.stringify({ id: 'r1', success: true, result: { logs: [] } })
  assert.deepEqual(parseResponse(wire), { id: 'r1', success: true, result: { logs: [] } })
})

test('failure response parses with error envelope', () => {
  const wire = JSON.stringify({
    id: 'r2', success: false,
    error: { code: 'COMMAND_FAILED', message: 'invalid regex' },
  })
  assert.deepEqual(parseResponse(wire), {
    id: 'r2', success: false,
    error: { code: 'COMMAND_FAILED', message: 'invalid regex' },
  })
})

test('garbage, missing fields, and malformed errors are rejected', () => {
  assert.equal(parseResponse('not json'), undefined)
  assert.equal(parseResponse('{}'), undefined)
  assert.equal(parseResponse('{"id":"x","success":false,"error":{"code":1,"message":"m"}}'), undefined)
})

test('legacy {"Error": "..."} frames surface their message (CommandHandler catch-all)', () => {
  // Contract-critical (diagnosed live 2026-10-09 via get_object on a missing
  // path): handler exceptions return {"Error": "Handler error: ..."} — no id,
  // Pascal-case key, not the snake_case envelope. The CLI accepts this shape.
  assert.equal(legacyErrorMessage('{"Error":"Handler error: Object not found at path: X"}'),
    'Handler error: Object not found at path: X')
  assert.equal(legacyErrorMessage('{"Error":"Unknown command: nope"}'), 'Unknown command: nope')
  // Not this shape:
  assert.equal(legacyErrorMessage('{"id":"x","success":true}'), undefined)
  assert.equal(legacyErrorMessage('{"Error":""}'), undefined)
  assert.equal(legacyErrorMessage('{"Error":42}'), undefined)
  assert.equal(legacyErrorMessage('not json'), undefined)
})

test('request ids are unique', () => {
  const ids = new Set(Array.from({ length: 100 }, () => makeRequest('ping').id))
  assert.equal(ids.size, 100)
})

test('UnityUseError renders type-tagged messages', () => {
  assert.equal(new UnityUseError('timeout', 'boom').message, '[timeout] boom')
  assert.equal(new UnityUseError('unity', 'boom', 'CODE').code, 'CODE')
})

test('UnityUseError carries the CLI-parity exit code and retryable flag', () => {
  // Mirrors UnityUseCore ExitCodeMap (locked there by tools/ExitCodeMappingTests.cs):
  // exit code = f(error.type), retryable = connection | timeout. The plugin never
  // process-exits, but DSH-side consumers read the same retry semantics.
  const cases: Array<[ErrorType, number, boolean]> = [
    ['unity', 1, false],
    ['cli', 2, false],
    ['connection', 3, true],
    ['protocol', 4, false],
    ['timeout', 5, true],
  ]
  for (const [type, code, retryable] of cases) {
    const err = new UnityUseError(type, 'boom')
    assert.equal(err.exitCode, code, `${type} -> exit code ${code}`)
    assert.equal(err.retryable, retryable, `${type} retryable=${retryable}`)
  }
})

test('UnityUseError carries the wire stamps only when a request was involved', () => {
  // The C# CLI's timeout error quotes both (Unity logs the dead response under
  // the request id; sentAt is the only safe --since anchor) — a client that
  // words its own message reads them off the error instead of re-deriving them.
  const plain = new UnityUseError('connection', 'no instance')
  assert.equal(plain.requestId, undefined)
  assert.equal(plain.sentAt, undefined)

  const wired = new UnityUseError('timeout', 'late', undefined, { requestId: 'abc', sentAt: '2026-12-10T19:07:00.1234567+08:00' })
  assert.equal(wired.requestId, 'abc')
  assert.equal(wired.sentAt, '2026-12-10T19:07:00.1234567+08:00')
  // The optional details change neither the message nor the classification.
  assert.equal(wired.message, '[timeout] late')
  assert.equal(wired.exitCode, 5)
  assert.equal(wired.retryable, true)
})
