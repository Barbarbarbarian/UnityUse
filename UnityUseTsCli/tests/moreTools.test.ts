/** What the last commands brought with it, and the paths of them no golden can take:
 *
 *   - float.TryParse and the number parser's white space (read off the .NET runtime
 *     the C# engine bundles, like every expected value in this suite)
 *   - the parameter dictionary click_ui / fill_input_field / run_usl send as text,
 *     and the indented document profile_analyze prints
 *   - capture_screenshot against a remote Player, or waiting for a file
 *   - the documentation commands: every chapter as its file stands, and a section
 *     name that walks out of the catalog */

import assert from 'node:assert/strict'
import { mkdirSync, writeFileSync } from 'node:fs'
import { hostname } from 'node:os'
import { join } from 'node:path'
import { test } from 'node:test'
import { tryParseInt32 } from '../src/args.ts'
import { connectionIsRemote, printScreenshotResult } from '../src/commands/capture_screenshot.ts'
import { jsonDocument, NON_FINITE_JSON_MESSAGE, Single } from '../src/commands/shared.ts'
import type { LiveConnection } from '../src/connection/manager.ts'
import { CLOSED_STDIN } from '../src/context.ts'
import { tryParseSingle } from '../src/dotnetText.ts'
import { stringifyElementIndented } from '../src/envelope.ts'
import type { CliIo } from '../src/io.ts'
import { JsonElement, JsonReadError } from '../src/jsonElement.ts'
import { run } from '../src/run.ts'
import { DOC_PRINTINGS, docPrintingText } from './docSections.ts'
import { okFrame, startFakeUnity } from './fake-unity.ts'
import { makeHarness } from './helpers.ts'
import type { Harness } from './helpers.ts'

// ── number parsing ─────────────────────────────────────────────────────────────

test('float.TryParse with NumberStyles.Float, the way --pos and --at are read', () => {
  assert.equal(tryParseSingle('960.5'), 960.5)
  assert.equal(tryParseSingle(' 960.5 '), 960.5)
  assert.equal(tryParseSingle('\t960.5\r\n'), 960.5)
  assert.equal(tryParseSingle('+5'), 5)
  assert.equal(tryParseSingle('.5'), 0.5)
  assert.equal(tryParseSingle('5.'), 5)
  assert.equal(tryParseSingle('1e5'), 100000)
  // a single, not a double: the nearest float is what the request carries
  assert.equal(tryParseSingle('1E-5'), Math.fround(1e-5))
  // under the single's range is zero, not a refusal — and keeps the sign
  assert.equal(tryParseSingle('1e-50'), 0)
  assert.ok(Object.is(tryParseSingle('-1e-50'), -0))
  // so is beyond it an infinity
  assert.equal(tryParseSingle('1e39'), Number.POSITIVE_INFINITY)
  assert.equal(tryParseSingle('3.4028236E38'), Number.POSITIVE_INFINITY)
  assert.equal(tryParseSingle('3.4028235E38'), 3.4028234663852886e38)
  // a single's precision, not a double's
  assert.equal(tryParseSingle('16777217'), 16777216)
  // NaN and the infinities by name, in any spelling of the case
  assert.ok(Number.isNaN(tryParseSingle('NaN')!))
  assert.ok(Number.isNaN(tryParseSingle('-nan')!))
  assert.equal(tryParseSingle('INFINITY'), Number.POSITIVE_INFINITY)
  assert.equal(tryParseSingle('+Infinity'), Number.POSITIVE_INFINITY)
  assert.equal(tryParseSingle('-Infinity'), Number.NEGATIVE_INFINITY)
  for (const text of ['1,5', '0x10', '1_000', '\u0663', '\uFF11\uFF15', '', '1e', 'e5', 'E5', '.', '+', '-', '1.2.3', '5f', '0.5D', '1 e5', '- 5', '1\u00A0', '\u00A05', '5\u200B', '0x1p3', '5.0e', '1e+']) {
    assert.equal(tryParseSingle(text), undefined, JSON.stringify(text))
  }
})

test('int.TryParse takes only the ASCII kind of white space at its ends', () => {
  assert.equal(tryParseInt32(' 123 '), 123)
  assert.equal(tryParseInt32('\t123\r\n'), 123)
  assert.equal(tryParseInt32('+0'), 0)
  assert.equal(tryParseInt32('00012'), 12)
  for (const text of [' 123\u00A0', '\u0085123', '\u3000123', '123\u200B', '\u00A0123']) {
    assert.equal(tryParseInt32(text), undefined, JSON.stringify(text))
  }
})

// ── what goes on the wire, what comes out ──────────────────────────────────────

test('the parameter dictionary is written indented, in the order it was filled', () => {
  assert.equal(
    jsonDocument([['path', 'Canvas/Menu'], ['instance_id', 42], ['x', new Single(960)], ['y', new Single(960.5)], ['submit', true]]),
    '{\n  "path": "Canvas/Menu",\n  "instance_id": 42,\n  "x": 960,\n  "y": 960.5,\n  "submit": true\n}',
  )
  // a single as System.Text.Json writes it
  assert.equal(jsonDocument([['x', new Single(1e20)], ['tiny', new Single(1e-7)], ['neg', new Single(-0)]]), '{\n  "x": 1E+20,\n  "tiny": 1E-07,\n  "neg": -0\n}')
  // strings through the default encoder
  assert.equal(jsonDocument([['value', 'a+b \u4E2D \u00DF \' <b>&`']]), '{\n  "value": "a\\u002Bb \\u4E2D \\u00DF \\u0027 \\u003Cb\\u003E\\u0026\\u0060"\n}')
  // NaN and an infinity parse as coordinates all right — and cannot be written
  assert.throws(() => jsonDocument([['x', new Single(Number.NaN)]]), { message: NON_FINITE_JSON_MESSAGE })
  assert.throws(() => jsonDocument([['y', new Single(Number.NEGATIVE_INFINITY)]]), { message: NON_FINITE_JSON_MESSAGE })
})

test('an element written back indented, the way profile_analyze prints the whole analysis', () => {
  const element = JsonElement.parse(
    '{"success":true,"a":[],"o":{},"n":[{"k":"v+w \\u4E2D","x":[[1.50,{"z":null}],true]}],"big":12345678901234567890,"neg":-0,"e":1E+05,'
      + '"s":"\\uD83D\\uDE00 \\u00E9 <b>&\'`","emp":"","dup":1,"dup":2}',
  )
  assert.equal(
    stringifyElementIndented(element),
    [
      '{',
      '  "success": true,',
      '  "a": [],',
      '  "o": {},',
      '  "n": [',
      '    {',
      '      "k": "v\\u002Bw \\u4E2D",',
      '      "x": [',
      '        [',
      '          1.50,',
      '          {',
      '            "z": null',
      '          }',
      '        ],',
      '        true',
      '      ]',
      '    }',
      '  ],',
      '  "big": 12345678901234567890,',
      '  "neg": -0,',
      '  "e": 1E+05,',
      '  "s": "\\uD83D\\uDE00 \\u00E9 \\u003Cb\\u003E\\u0026\\u0027\\u0060",',
      '  "emp": "",',
      '  "dup": 1,',
      '  "dup": 2',
      '}',
    ].join('\n'),
  )
  const roots: readonly (readonly [string, string])[] = [['{}', '{}'], ['[]', '[]'], ['5', '5'], ['"x"', '"x"'], ['null', 'null'], ['[{}]', '[\n  {}\n]'], ['[[[1]]]', '[\n  [\n    [\n      1\n    ]\n  ]\n]']]
  for (const [text, expected] of roots) assert.equal(stringifyElementIndented(JsonElement.parse(text)), expected, text)
  // a string with a lone surrogate cannot be written back: the reader refuses it
  assert.throws(() => stringifyElementIndented(JsonElement.parse('{"k":"a\\ud800b"}')), {
    message: 'Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.',
  })
})

// ── capture_screenshot ─────────────────────────────────────────────────────────

async function print(frame: string, isRemote: boolean, fileWaitMs = 0, arrange?: (dir: string) => void): Promise<string[]> {
  const h = await makeHarness()
  try {
    arrange?.(h.dir)
    await printScreenshotResult(h.ctx, frame, isRemote, fileWaitMs)
    return h.stdout().split('\n').slice(0, -1)
  } finally {
    h.close()
  }
}

const scheduled = okFrame({ success: true, file_path: 'Temp/a.png', task_id: 'task_shot_1', message: 'written at the end of the frame' })
const howToWait = 'Wait: UnityUse await_log --filter "task completed id=task_shot_1" --since "2026-01-02T03:04:05.6789012+00:00"'

test('a remote Player: the file is on the other machine, nothing is looked for here', async () => {
  assert.deepEqual(await print(okFrame({ success: true, file_path: 'Temp/a.png' }), true), ['Screenshot scheduled (remote): Temp/a.png'])
  assert.deepEqual(await print(scheduled, true), ['Task: task_shot_1', howToWait, 'Screenshot scheduled (remote): Temp/a.png'])
  // without a result wrapper
  assert.deepEqual(await print('{"id":"<ID>","success":true,"file_path":"Temp/bare.png"}', true), ['Screenshot saved (remote): Temp/bare.png'])
})

test('a scheduled capture whose file does not show up in time is said so, not reported as saved', async () => {
  const missing = okFrame({ success: true, file_path: 'Temp/never.png', message: 'scheduled' })
  const notVisible = 'File not visible locally yet — use the Task status/marker above for the authoritative result.'
  assert.deepEqual(await print(missing, false), ['Screenshot scheduled (async): Temp/never.png', notVisible])
})

test('a scheduled capture: only a file with something in it counts as written', async () => {
  const at = (name: string): string => okFrame({ success: true, file_path: `Temp/${name}`, message: 'scheduled' })
  const notVisible = 'File not visible locally yet — use the Task status/marker above for the authoritative result.'
  // an empty file is not "written"
  assert.deepEqual(
    await print(at('empty.png'), false, 0, (dir) => {
      mkdirSync(join(dir, 'Temp'), { recursive: true })
      writeFileSync(join(dir, 'Temp', 'empty.png'), '')
    }),
    ['Screenshot scheduled (async): Temp/empty.png', notVisible],
  )
  // neither is a directory of that name
  assert.deepEqual(
    await print(at('folder.png'), false, 0, (dir) => mkdirSync(join(dir, 'Temp', 'folder.png'), { recursive: true })),
    ['Screenshot scheduled (async): Temp/folder.png', notVisible],
  )
  // one that shows up a moment later is
  const h = await makeHarness()
  try {
    mkdirSync(join(h.dir, 'Temp'), { recursive: true })
    const timer = setTimeout(() => writeFileSync(join(h.dir, 'Temp', 'late.png'), 'PNG'), 450)
    await printScreenshotResult(h.ctx, at('late.png'), false, 2_000)
    clearTimeout(timer)
    assert.deepEqual(h.stdout().split('\n').slice(0, -1), ['Screenshot scheduled (async): Temp/late.png', 'Screenshot saved: Temp/late.png'])
  } finally {
    h.close()
  }
})

test('a file_path that is not a string is not read: the exception escapes to the connection wrapper', async () => {
  await assert.rejects(print(okFrame({ success: true, file_path: 5 }), false), JsonReadError)
})

test('is the target remote: a TCP host that is not this machine', async () => {
  const connection: LiveConnection = { pipeName: null, tcpHost: '127.0.0.1', tcpPort: 62211, token: null, sendCommand: async () => null, close: () => {} }
  assert.equal(await connectionIsRemote(connection), false)
  assert.equal(await connectionIsRemote({ ...connection, tcpHost: 'localhost' }), false)
  assert.equal(await connectionIsRemote({ ...connection, tcpHost: '::1' }), false)
  assert.equal(await connectionIsRemote({ ...connection, tcpHost: null }), false)
  // this machine's own name resolves to its own addresses
  assert.equal(await connectionIsRemote({ ...connection, tcpHost: hostname() }), false)
  // an address that is not this machine's (TEST-NET-1, pure literal — no network lookup)
  assert.equal(await connectionIsRemote({ ...connection, tcpHost: '192.0.2.1' }), true)
})

// ── await_log ──────────────────────────────────────────────────────────────────

/** The engine driven through a harness's streams, the way the entry point does it. */
function driven(harness: Harness, argv: readonly string[]): Promise<number> {
  const io: CliIo = { out: harness.ctx.out, write: harness.ctx.write, err: harness.ctx.err }
  return run(argv, io, { cwd: harness.dir, env: harness.ctx.env, log: harness.ctx.log, stdin: harness.ctx.stdin })
}

async function until(read: () => boolean, what: string, budgetMs = 60_000): Promise<void> {
  const limit = Date.now() + budgetMs
  while (!read()) {
    if (Date.now() > limit) throw new Error(`timed out waiting for ${what}`)
    await new Promise((resolve) => setTimeout(resolve, 20))
  }
}

test('await_log: a connection failure inside the wait window leaves no exit code behind once the marker arrives', async () => {
  // An Editor inside a reload window: the pipe is alive, nothing answers. It comes
  // back while the wait is on — a transition no golden can stage, and the point of
  // this test: the failed attempts report a typed, retryable connection failure,
  // and that code must not outlive the wait once the marker is in.
  const message = '[UnityUse] task completed id=play_mode_7c1e status=completed'
  // projectIsRunDir: the command runs inside the instance's project, so the pair is
  // unique even with a real Editor's pipe sitting next to it
  const instance: { name: string; silent: boolean; projectIsRunDir: boolean; respond: Record<string, string> } = {
    name: 'reloadinggame',
    silent: true,
    projectIsRunDir: true,
    respond: { get_logs: okFrame({ success: true, logs: [{ timestamp: '2026-01-02T03:05:00.0000000+00:00', level: 'Log', message }], count: 1 }) },
  }
  const harness = await makeHarness()
  const fake = await startFakeUnity([instance], harness.dir)
  try {
    const waiting = driven(harness, ['--json', 'await_log', '--filter', 'task completed id=play_mode_7c1e', '--since', '2026-01-02T03:04:05.6789012+00:00', '--timeout=30'])
    await until(() => harness.stderrLines().some((line) => line.includes('instance resolution failed')), 'the failed first resolution')
    assert.equal(fake.requests.filter((request) => request.command === 'get_logs').length, 0, 'nothing was asked yet: the editor was not answering')

    instance.silent = false
    const code = await waiting

    assert.equal(code, 0, 'a wait that ends in a match is a success, whatever the earlier attempts reported')
    const document = JSON.parse(harness.stdout()) as { success: boolean; result: { count: number; logs: { message: string }[] } }
    assert.equal(document.success, true)
    assert.equal(document.result.count, 1)
    assert.equal(document.result.logs[0]!.message, message)
  } finally {
    await fake.close()
    harness.close()
  }
})

// ── the documentation ──────────────────────────────────────────────────────────

async function docs(argv: readonly string[]): Promise<{ code: number; stdout: string; stderr: string[] }> {
  let stdout = ''
  const stderr: string[] = []
  const io: CliIo = {
    out: (line) => {
      stdout += `${line}\n`
    },
    write: (text) => {
      stdout += text
    },
    err: (line) => {
      stderr.push(line)
    },
  }
  const code = await run(argv, io, { log: { fileLog: () => {}, trace: () => {} }, stdin: CLOSED_STDIN })
  return { code, stdout, stderr }
}

test('every chapter of the documentation is printed as its file stands', async () => {
  // The table (every chapter, every spelling of a name that selects one) is shared
  // with the recorder and the bundle smoke, which hold the C# engine and the built
  // bundle to the same files
  for (const printing of DOC_PRINTINGS) {
    const name = `UnityUse ${printing.argv.join(' ')}`
    const outcome = await docs(printing.argv)
    assert.equal(outcome.code, 0, name)
    assert.deepEqual(outcome.stderr, [], name)
    assert.equal(outcome.stdout, docPrintingText(printing), name)
  }
})

test('a section name is a catalog key: nothing outside the catalog is looked up on disk', async () => {
  const unknown = (section: string): string[] => [`Error: Unknown section '${section}' for script_ref. Available: addon, builtin, csharp_diff, safety`]

  // A name that walks out of the catalog — whatever a relative path would reach from
  // a root. Both engines refuse it everywhere now (the C# disk fallback used to
  // follow the ".." when a Docs/Embedded sat five levels up); the goldens hold the
  // recorded side, this test the branches around it
  const outside = await docs(['script_ref', '../workflow/overview'])
  assert.equal(outside.code, 2)
  assert.equal(outside.stdout, '')
  assert.deepEqual(outside.stderr, unknown('../workflow/overview'))

  // A backslash becomes a slash only after the surrounding slashes were trimmed —
  // so this one is no `safety` either
  assert.deepEqual((await docs(['script_ref', '\\safety\\'])).stderr, unknown('\\safety\\'))
})
