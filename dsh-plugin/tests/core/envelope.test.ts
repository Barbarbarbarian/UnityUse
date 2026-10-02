/** Envelope contract tests — fixtures encode the C# wire shapes from
 * UnityUseCore/CommandModels.cs. When the C# contract changes, change these
 * fixtures FIRST, then the code. */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { makeRequest, makeRequestWith, parseResponse, UnityUseError } from '../../src/core/envelope.ts'

test('makeRequestWith encodes parameters as an embedded JSON string', () => {
  const req = makeRequestWith('get_logs', { level: 'error', count: 5 })
  assert.equal(req.command, 'get_logs')
  assert.ok(req.id.length > 0)
  assert.deepEqual(JSON.parse(req.parametersJson!), { level: 'error', count: 5 })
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

test('request ids are unique', () => {
  const ids = new Set(Array.from({ length: 100 }, () => makeRequest('ping').id))
  assert.equal(ids.size, 100)
})

test('UnityUseError renders type-tagged messages', () => {
  assert.equal(new UnityUseError('timeout', 'boom').message, '[timeout] boom')
  assert.equal(new UnityUseError('unity', 'boom', 'CODE').code, 'CODE')
})
