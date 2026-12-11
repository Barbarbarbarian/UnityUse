/** The --json pipeline and the text-mode response check (envelope.ts = UnityCommandBase's
 * `EmitRawJsonIfEnabled` / `ProcessResponse`). The rewritten documents below are what
 * the C# engine printed for the same frames — its writer is JsonElement.WriteTo
 * through an Utf8JsonWriter with the relaxed encoder, probed on the bundled runtime. */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { emitRawJson, extractErrorMessage, processResponse, stringProperty } from '../src/envelope.ts'
import { EXIT_UNITY, mapExitCode } from '../src/exitCodes.ts'
import { JsonElement } from '../src/jsonElement.ts'
import { makeHarness } from './helpers.ts'
import type { Harness } from './helpers.ts'

async function jsonHarness(): Promise<Harness> {
  return makeHarness({ json: true })
}

test('--json off: emitRawJson says "not handled" and prints nothing', async () => {
  const h = await makeHarness()
  assert.equal(emitRawJson(h.ctx, '{"id":1,"success":true,"result":{}}'), false)
  assert.equal(h.stdout(), '')
  assert.equal(h.ctx.exitCode, 0)
  h.close()
})

test('--json: a plain success goes out byte for byte', async () => {
  const h = await jsonHarness()
  const frame = '{\n  "id":  "x1",\n  "success" : true,\n  "result": { "n": 1.0, "s": "中\\u0041" }\n}'
  assert.equal(emitRawJson(h.ctx, frame), true)
  assert.equal(h.stdout(), `${frame}\n`)
  assert.equal(h.ctx.exitCode, 0)
  h.close()
})

test('--json: a document that is not JSON, or not an object, is printed as it came', async () => {
  for (const frame of ['', 'not json at all', '[1,2]', '42', '"text"', 'null']) {
    const h = await jsonHarness()
    assert.equal(emitRawJson(h.ctx, frame), true, frame)
    assert.equal(h.stdout(), `${frame}\n`, frame)
    assert.equal(h.ctx.exitCode, 0)
    h.close()
  }
})

test('--json: a failure is lifted into the standard envelope, everything else kept after it', async () => {
  const h = await jsonHarness()
  // As the C# engine printed it: strings re-escaped by the relaxed writer, numbers as they came
  const input = '{"id":"a1","success":false,"error":{"message":"中 \\"q\\" \\\\ \\n \\t \\b \\f \\u0001 \\u007f \\u00e9 \\ud83d\\ude00 \' < > & + '
    + '`"},"result":{"n1":1.0,"n2":1E+05,"n3":12345678901234567890,"n4":-0,"n5":0.10,"big":18446744073709551615,'
    + '"dec":1.5e-7,"s":"\\u4e2d\\u6587 \\n</script>"},"arr":[1.50,{"x":[null,true,"a\\u0022b"]}],"_reminder":"r"}'
  const expected = '{"id":"a1","success":false,"error":{"message":"中 \\"q\\" \\\\ \\n \\t \\b \\f \\u0001 \\u007F é \\uD83D\\uDE00 \' < > & + `",'
    + '"type":"unity","exit_code":1,"retryable":false},'
    + '"result":{"n1":1.0,"n2":1E+05,"n3":12345678901234567890,"n4":-0,"n5":0.10,"big":18446744073709551615,"dec":1.5e-7,'
    + '"s":"中文 \\n</script>"},"arr":[1.50,{"x":[null,true,"a\\"b"]}],"_reminder":null}'
  assert.equal(emitRawJson(h.ctx, input), true)
  assert.equal(h.stdout(), `${expected}\n`)
  assert.equal(h.stderr(), '')
  assert.equal(h.ctx.exitCode, EXIT_UNITY)
  h.close()
})

test('--json: the legacy {"Error"} frame', async () => {
  const h = await jsonHarness()
  emitRawJson(h.ctx, '{"Error":"Object not found","protocol_version":1}')
  assert.equal(
    h.stdout(),
    '{"id":null,"success":false,"error":{"message":"Object not found","type":"unity","exit_code":1,"retryable":false},"protocol_version":1,"_reminder":null}\n',
  )
  assert.equal(h.ctx.exitCode, EXIT_UNITY)
  h.close()
})

test('--json: where the message and the type come from', async () => {
  const cases: readonly [string, string][] = [
    // top-level failure
    ['{"id":1,"success":false}', '{"id":1,"success":false,"error":{"message":"command failed","type":"unity","exit_code":1,"retryable":false},"_reminder":null}'],
    ['{"id":1,"success":false,"error":"boom"}', '{"id":1,"success":false,"error":{"message":"boom","type":"unity","exit_code":1,"retryable":false},"_reminder":null}'],
    ['{"id":1,"success":false,"error":{"message":"m","type":"dirty_scene"}}', '{"id":1,"success":false,"error":{"message":"m","type":"dirty_scene","exit_code":1,"retryable":false},"_reminder":null}'],
    ['{"id":1,"success":false,"error":{"message":"m"},"error_type":"timeout"}', '{"id":1,"success":false,"error":{"message":"m","type":"timeout","exit_code":1,"retryable":false},"error_type":"timeout","_reminder":null}'],
    ['{"id":1,"success":false,"error":{"message":"m","type":"a"},"error_type":"b"}', '{"id":1,"success":false,"error":{"message":"m","type":"a","exit_code":1,"retryable":false},"error_type":"b","_reminder":null}'],
    // the error's own Error field is dropped from the tail
    ['{"id":null,"Error":"e1","Error2":true}', '{"id":null,"success":false,"error":{"message":"e1","type":"unity","exit_code":1,"retryable":false},"Error2":true,"_reminder":null}'],
    // business failure inside result
    ['{"id":1,"success":true,"result":{"success":false,"error":{"message":"bad regex"}}}', '{"id":1,"success":false,"error":{"message":"bad regex","type":"unity","exit_code":1,"retryable":false},"result":{"success":false,"error":{"message":"bad regex"}},"_reminder":null}'],
    ['{"id":1,"success":true,"result":{"success":false,"error":"flat"}}', '{"id":1,"success":false,"error":{"message":"flat","type":"unity","exit_code":1,"retryable":false},"result":{"success":false,"error":"flat"},"_reminder":null}'],
    ['{"id":1,"success":true,"result":{"success":false,"message":"scene is dirty","error_type":"dirty_scene"}}', '{"id":1,"success":false,"error":{"message":"scene is dirty","type":"dirty_scene","exit_code":1,"retryable":false},"result":{"success":false,"message":"scene is dirty","error_type":"dirty_scene"},"_reminder":null}'],
    ['{"id":1,"success":true,"result":{"success":false,"errors":[{"line":1,"message":""},{"message":"first","line":2},{"message":"second"}]}}', '{"id":1,"success":false,"error":{"message":"first","type":"unity","exit_code":1,"retryable":false},"result":{"success":false,"errors":[{"line":1,"message":""},{"message":"first","line":2},{"message":"second"}]},"_reminder":null}'],
    ['{"id":1,"success":true,"result":{"success":false,"errors":[]}}', '{"id":1,"success":false,"error":{"message":"command failed","type":"unity","exit_code":1,"retryable":false},"result":{"success":false,"errors":[]},"_reminder":null}'],
    // a result with an error and no success guard (a Runtime Player's {error: ...} return)
    ['{"id":1,"success":true,"result":{"error":{"message":"no camera"}}}', '{"id":1,"success":false,"error":{"message":"no camera","type":"unity","exit_code":1,"retryable":false},"result":{"error":{"message":"no camera"}},"_reminder":null}'],
    ['{"id":1,"success":true,"result":{"error":"late"}}', '{"id":1,"success":false,"error":{"message":"late","type":"unity","exit_code":1,"retryable":false},"result":{"error":"late"},"_reminder":null}'],
    // an error field beside a true success is not a failure; neither is a null one
    ['{"id":1,"success":true,"result":{"success":true,"error":"kept"}}', '{"id":1,"success":true,"result":{"success":true,"error":"kept"}}'],
    ['{"id":1,"success":true,"result":{"error":null}}', '{"id":1,"success":true,"result":{"error":null}}'],
    ['{"id":1,"success":true,"result":{"success":"false"}}', '{"id":1,"success":true,"result":{"success":"false"}}'],
  ]
  for (const [frame, expected] of cases) {
    const h = await jsonHarness()
    assert.equal(emitRawJson(h.ctx, frame), true, frame)
    assert.equal(h.stdout(), `${expected}\n`, frame)
    assert.equal(h.ctx.exitCode, expected.includes('"success":false') ? EXIT_UNITY : 0, frame)
    h.close()
  }
})

test('--json: the two success transforms — children_summary → children, property_entries → properties', async () => {
  const h = await jsonHarness()
  const frame = '{\n "id": 1,\n "success": true,\n "result": {\n  "name": "Player",\n  "children_summary": [ { "name": "Cam", "component_count": 1 } ],\n'
    + '  "componentDetails": [\n   { "type": "Transform", "properties": "x: 1\\ny: 2", "property_entries": [ { "key": "x", "value": 1.0, "display": "1" } ], "extra": null },\n'
    + '   { "type": "MeshFilter", "properties": "none" }\n  ]\n }\n}'
  assert.equal(emitRawJson(h.ctx, frame), true)
  assert.equal(
    h.stdout(),
    '{"id":1,"success":true,"result":{"name":"Player","children":[{"name":"Cam","component_count":1}],'
      + '"componentDetails":[{"type":"Transform","extra":null,"properties":[{"key":"x","value":1.0,"display":"1"}]},'
      + '{"type":"MeshFilter","properties":"none"}]}}\n',
  )
  assert.equal(h.ctx.exitCode, 0)
  h.close()
})

test('--json: the transforms apply only where the contract names them — result.children_summary and result.componentDetails[]', async () => {
  const untouched = [
    '{"result":{"a":{"children_summary":[1]}}}',
    '{"children_summary":[1]}',
    '{"result":{"componentDetails":{"property_entries":[]}}}',
    '{"result":{"componentDetails":[{"nested":{"property_entries":[]}}]}}',
    '{"result":{"componentDetails":[{"property_entries":null}]}}',
    '{"result":{"other":[{"property_entries":[]} ]}}',
  ]
  for (const frame of untouched) {
    const h = await jsonHarness()
    assert.equal(emitRawJson(h.ctx, frame), true, frame)
    assert.equal(h.stdout(), `${frame}\n`, frame)
    h.close()
  }
})

test('--json: a failure whose kept fields carry a transform is rewritten the same way', async () => {
  const h = await jsonHarness()
  emitRawJson(h.ctx, '{"id":1,"success":true,"result":{"success":false,"children_summary":[]}}')
  assert.equal(
    h.stdout(),
    '{"id":1,"success":false,"error":{"message":"command failed","type":"unity","exit_code":1,"retryable":false},"result":{"success":false,"children":[]},"_reminder":null}\n',
  )
  h.close()
})

test('--json: a lone surrogate in the failure message is refused, as the relaxed writer refuses it', async () => {
  const h = await jsonHarness()
  assert.throws(() => emitRawJson(h.ctx, '{"Error":"\\ud800"}'), /Cannot read incomplete UTF-16 JSON text as string with missing low surrogate\./)
  h.close()
})

test('text mode: the reminder goes to stderr and the response is not a failure', async () => {
  const h = await makeHarness()
  assert.equal(processResponse(h.ctx, '{"id":1,"success":true,"_reminder":"tip: addons","result":{}}'), false)
  assert.equal(h.stdout(), '')
  assert.deepEqual(h.stderrLines(), ['tip: addons'])
  assert.equal(h.ctx.exitCode, 0)
  h.close()
})

test('text mode: an empty or non-string reminder is silent', async () => {
  for (const frame of ['{"success":true,"_reminder":""}', '{"success":true,"_reminder":null}', '{"success":true,"_reminder":["x"]}', '{"success":true}']) {
    const h = await makeHarness()
    assert.equal(processResponse(h.ctx, frame), false, frame)
    assert.equal(h.stderr(), '', frame)
    h.close()
  }
})

test('text mode: a top-level failure is an error line, exit code 1, and stops the command', async () => {
  const h = await makeHarness()
  assert.equal(processResponse(h.ctx, '{"id":1,"success":false,"_reminder":"r","error":{"message":"no such object"},"result":null}'), true)
  assert.deepEqual(h.stderrLines(), ['r', 'Error: no such object'])
  assert.equal(h.stdout(), '')
  assert.equal(h.ctx.exitCode, EXIT_UNITY)
  h.close()
})

test('text mode: a bare success:false has nothing to say — but still stops the command', async () => {
  const h = await makeHarness()
  assert.equal(processResponse(h.ctx, '{"id":1,"success":false}'), true)
  assert.equal(h.stderr(), '')
  assert.equal(h.ctx.exitCode, 0)
  h.close()
})

test('text mode: a string error is its own message; a missing message is "Unknown error"', async () => {
  const h = await makeHarness()
  processResponse(h.ctx, '{"success":false,"error":"legacy text"}')
  processResponse(h.ctx, '{"success":false,"error":{"code":5}}')
  processResponse(h.ctx, '{"success":false,"error":null}')
  assert.deepEqual(h.stderrLines(), ['Error: legacy text', 'Error: Unknown error', 'Error: Unknown error'])
  h.close()
})

test('text mode: what is not JSON is reported, with the first 120 characters', async () => {
  const h = await makeHarness()
  const garbage = 'x'.repeat(200)
  assert.equal(processResponse(h.ctx, garbage), true)
  assert.equal(processResponse(h.ctx, '[1,2]'), true)
  assert.equal(processResponse(h.ctx, '{"a":1,}'), true)
  // the reminder read itself can fail: same report
  assert.equal(processResponse(h.ctx, '{"success":true,"_reminder":"\\ud800"}'), true)
  assert.equal(h.ctx.exitCode, mapExitCode('protocol'))
  assert.deepEqual(h.stderrLines(), [
    `Error: Unity response is not valid JSON: ${'x'.repeat(120)}...`,
    'Error: Unity response is not valid JSON: [1,2]',
    'Error: Unity response is not valid JSON: {"a":1,}',
    'Error: Unity response is not valid JSON: {"success":true,"_reminder":"\\ud800"}',
  ])
  h.close()
})

test('extractErrorMessage / stringProperty read the way the C# helpers do', () => {
  const parse = (text: string): JsonElement => JsonElement.parse(text)
  assert.equal(extractErrorMessage(parse('{"message":"m"}')), 'm')
  assert.equal(extractErrorMessage(parse('{"message":"m","other":1}')), 'm')
  assert.equal(extractErrorMessage(parse('{"message":null}')), 'Unknown error')
  assert.equal(extractErrorMessage(parse('{}')), 'Unknown error')
  assert.equal(extractErrorMessage(parse('"text"')), 'text')
  assert.equal(extractErrorMessage(parse('5')), 'Unknown error')
  assert.equal(extractErrorMessage(parse('null')), 'Unknown error')
  assert.equal(stringProperty(parse('{"a":"x"}'), 'a'), 'x')
  assert.equal(stringProperty(parse('{"a":1}'), 'a'), null)
  assert.equal(stringProperty(parse('{}'), 'a'), null)
  assert.throws(() => extractErrorMessage(parse('{"message":"\\ud800"}')), /incomplete UTF-16/)
})
