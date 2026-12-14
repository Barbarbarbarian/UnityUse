/** The pieces the three execute commands share — reading --args, and printing a
 * script's result — plus what execute_stdin makes of stdin. The expected JSON text
 * is what System.Text.Json produced for the same input on the bundled runtime (a
 * Dictionary<string, object> read and written again); the expected output lines are
 * locked against the C# engine by the goldens, which is where the full documents
 * are compared. */

import assert from 'node:assert/strict'
import { writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { test } from 'node:test'
import { EXIT_UNITY } from '../src/exitCodes.ts'
import { executeStdinCommand } from '../src/commands/execute_stdin.ts'
import { levelIndicator } from '../src/commands/get_logs.ts'
import { printScriptResult } from '../src/commands/scriptResult.ts'
import { parseScriptArgs } from '../src/commands/shared.ts'
import { makeHarness } from './helpers.ts'
import type { Harness } from './helpers.ts'
import { okFrame } from './fake-unity.ts'

const lines = (h: Harness): string[] => h.stdout().split('\n').filter((line, index, all) => index < all.length - 1)

async function argsOf(argsFile: string | null, argsJson: string | null): Promise<ReturnType<typeof parseScriptArgs>> {
  const h = await makeHarness()
  try {
    return parseScriptArgs(h.ctx, argsFile, argsJson)
  } finally {
    h.close()
  }
}

test('--args absent: no arguments, and nothing to report', async () => {
  assert.deepEqual(await argsOf(null, null), { ok: true, args: null })
  assert.deepEqual(await argsOf(null, ''), { ok: true, args: null })
  // a JSON null is no arguments either
  assert.deepEqual(await argsOf(null, 'null'), { ok: true, args: null })
  assert.deepEqual(await argsOf(null, '{}'), { ok: true, args: '{}' })
})

test('--args: a JSON object goes on the wire as it came, numbers included', async () => {
  assert.deepEqual(await argsOf(null, '{"n":1.0,"big":12345678901234567890,"neg":-0,"arr":[1.50,true,null]}'), {
    ok: true,
    args: '{"n":1.0,"big":12345678901234567890,"neg":-0,"arr":[1.50,true,null]}',
  })
  assert.deepEqual(await argsOf(null, ' { "spaced" : 1 } '), { ok: true, args: '{"spaced":1}' })
})

test('--args: a repeated key keeps its first place and takes its last value', async () => {
  assert.deepEqual(await argsOf(null, '{"a":1,"a":2,"b":0}'), { ok: true, args: '{"a":2,"b":0}' })
  assert.deepEqual(await argsOf(null, '{"a":1,"b":0,"a":{"x":9}}'), { ok: true, args: '{"a":{"x":9},"b":0}' })
})

test('--args: a string value is written as a .NET string (default encoder); a nested document is copied as it stood', async () => {
  assert.deepEqual(await argsOf(null, '{"s":"中 \\"q\\" \\\\ \\n \\u0001 \\u00e9 \\ud83d\\ude00 \' < > & + `"}'), {
    ok: true,
    args: '{"s":"\\u4E2D \\u0022q\\u0022 \\\\ \\n \\u0001 \\u00E9 \\uD83D\\uDE00 \\u0027 \\u003C \\u003E \\u0026 \\u002B \\u0060"}',
  })
  // escapes and whitespace inside a nested value are Unity's to read again, not this side's to normalize
  // (the text between values is not part of a value: only what is inside the braces is copied)
  assert.deepEqual(await argsOf(null, '{"o":{ "x" : "\\u0041" }, "e": {}}'), { ok: true, args: '{"o":{ "x" : "\\u0041" },"e":{}}' })
  // a lone surrogate cannot be a .NET string: it becomes the replacement character, as the serializer writes it
  assert.deepEqual(await argsOf(null, '{"s":"\\ud800"}'), { ok: true, args: '{"s":"\\uFFFD"}' })
})

test('--args: what a shell hands over — outer quotes, backslash-escaped quotes', async () => {
  assert.deepEqual(await argsOf(null, '\'{"name":"Enemy"}\''), { ok: true, args: '{"name":"Enemy"}' })
  assert.deepEqual(await argsOf(null, '{\\"name\\":\\"Enemy\\"}'), { ok: true, args: '{"name":"Enemy"}' })
  // the same, in PowerShell single quotes with escaped inner quotes
  assert.deepEqual(await argsOf(null, "'{\\\"name\\\":\\\"Enemy\\\"}'"), { ok: true, args: '{"name":"Enemy"}' })
  // A quote on its own: nothing to strip, not an object, reported. (The C# engine
  // crashes on this argument — it cuts both ends off a one-character string — and
  // reports an internal error with exit code 2; this engine says what is wrong, same
  // code. Deliberate: a crash is not a contract worth copying.)
  assert.deepEqual(await argsOf(null, '"'), { ok: false })
  assert.deepEqual(await argsOf(null, "'"), { ok: false })
})

test('--args that is not an object of arguments is reported, with what was received', async () => {
  for (const text of ['[1,2]', '12', 'true', '12.5', '   ', '{', "{'a':1}", '{"a":1,}', '{"a":1} x', '{"a":']) {
    const h = await makeHarness()
    try {
      assert.deepEqual(parseScriptArgs(h.ctx, null, text), { ok: false }, text)
      assert.equal(h.stderrLines().length, 2, text)
      assert.match(h.stderrLines()[0]!, /^Error: Invalid JSON for --args: /, text)
      assert.equal(h.stderrLines()[1], `Error: Received: ${text}`)
    } finally {
      h.close()
    }
  }
})

test('--args-file wins over --args, and a byte-order mark in the file is consumed', async () => {
  const h = await makeHarness()
  try {
    writeFileSync(join(h.dir, 'args.json'), '\uFEFF{"from":"file"}')
    assert.deepEqual(parseScriptArgs(h.ctx, 'args.json', '{"from":"arg"}'), { ok: true, args: '{"from":"file"}' })
  } finally {
    h.close()
  }
  const missing = await makeHarness()
  try {
    assert.deepEqual(parseScriptArgs(missing.ctx, 'no-such-file.json', '{"a":1}'), { ok: false })
    assert.match(missing.stderrLines()[0]!, /^Error: Failed to read --args-file 'no-such-file\.json': /)
  } finally {
    missing.close()
  }
})

// ── printing a script's result ─────────────────────────────────────────────────

test('a successful script: the output, the objects, the return value, the hints', async () => {
  const h = await makeHarness()
  try {
    printScriptResult(
      h.ctx,
      okFrame({
        success: true,
        data: { output: ['hello', '', null, 'world'], objects: [{ name: 'Cube', path: 'Root/Cube' }, { name: '灯' }], return_value: 42 },
        llm_hints: [{ code: 'ADDON', message: 'this is a common task', suggestion: 'list_addons --query create' }, { code: 'BARE', message: 'no suggestion' }],
      }),
    )
    assert.deepEqual(lines(h), [
      'Script executed successfully.',
      '',
      'Output:',
      '  hello',
      '  world',
      '',
      'Objects (2):',
      '  - Cube (Root/Cube)',
      '  - 灯 (?)',
      '',
      'Return value: 42',
      '',
      'Hints:',
      '  [ADDON] this is a common task',
      '    → list_addons --query create',
      '  [BARE] no suggestion',
    ])
    assert.equal(h.ctx.exitCode, 0)
  } finally {
    h.close()
  }
})

test('a return value is printed as its value: a string bare, a document as its text, null and absent not at all', async () => {
  const print = async (data: unknown): Promise<string[]> => {
    const h = await makeHarness()
    try {
      printScriptResult(h.ctx, okFrame({ success: true, data }))
      return lines(h).slice(1)
    } finally {
      h.close()
    }
  }
  assert.deepEqual(await print({ return_value: 'done' }), ['', 'Return value: done'])
  assert.deepEqual(await print({ return_value: { a: 1, b: [1.5] } }), ['', 'Return value: {"a":1,"b":[1.5]}'])
  assert.deepEqual(await print({ return_value: '中文 😀 <b>&' }), ['', 'Return value: 中文 😀 <b>&'])
  assert.deepEqual(await print({ returnValue: 'camel' }), ['', 'Return value: camel'])
  assert.deepEqual(await print({ return_value: null }), [])
  assert.deepEqual(await print({}), [])
})

test('a script that logged nothing says so; one that logged past the cap says how much is missing', async () => {
  const print = async (data: unknown): Promise<string[]> => {
    const h = await makeHarness()
    try {
      printScriptResult(h.ctx, okFrame({ success: true, data }))
      return lines(h).slice(1)
    } finally {
      h.close()
    }
  }
  assert.deepEqual(await print({ output: [] }), ['', 'Output: (none — script ran but log()/print() was not reached)'])
  assert.deepEqual(await print({ output: ['', null] }), ['', 'Output: (none — script ran but log()/print() was not reached)'])
  assert.deepEqual(await print({ output: ['a'], output_truncated: 12 }), ['', 'Output:', '  a', '  (+12 more output lines not captured — per-script capture cap reached; narrow the logging to see all)'])
  assert.deepEqual(await print({ objects: [] }), [])
  assert.deepEqual(await print({ objects: [{ name: 'A' }], objects_truncated: 3 }), ['', 'Objects (1):', '  - A (?)', '  (+3 more objects created but not listed — tracking cap reached)'])
})

test('Unity console errors and the Play-session notice are said, on stdout', async () => {
  const h = await makeHarness()
  try {
    printScriptResult(
      h.ctx,
      okFrame({
        success: true,
        play_session_only: true,
        persistence_note: 'these objects vanish when Play mode ends',
        data: { unity_console_errors: ['Saving Prefab with missing script: Assets/P.prefab', '', 'Second'] },
      }),
    )
    assert.deepEqual(lines(h), [
      'Script executed successfully.',
      '',
      'Play session only: these objects vanish when Play mode ends',
      '',
      'Unity console errors (2) — script ran but Unity rejected an operation:',
      '  ! Saving Prefab with missing script: Assets/P.prefab',
      '  ! Second',
    ])
  } finally {
    h.close()
  }
})

test('a failed script: exit code 1, errors and hints first, then what it printed and created before failing', async () => {
  const h = await makeHarness()
  try {
    printScriptResult(
      h.ctx,
      okFrame({
        success: false,
        errors: [
          {
            line: 12,
            column: 9,
            message: "Object not found at path: Player/Missing  \n  (did you mean Player/Model?)",
            code: 'var c = GameObject.Find("Player/Missing");',
            stack_trace: 'UCMD.Runtime.ThrowHelper.ThrowNotFound()\n   at UCMD.Executor.Run()',
            variable_dump: 'self = Player (id: -12)  \nname = "Player/Missing"\t\n',
          },
          { line: 0, column: 3, message: 'a column without a line' },
          { message: '' },
          {},
        ],
        llm_hints: [{ code: 'LAST_CREATED_OBJECTS', message: 'objects so far' }],
        data: {
          output: ['step 1 ok', '', 'step 2 ok', ...Array.from({ length: 205 }, (_v, i) => `line ${i}`)],
          objects: Array.from({ length: 5 }, (_v, i) => ({ name: `Cube${i}` })),
          objects_truncated: 2,
        },
      }),
    )
    const out = lines(h)
    assert.equal(h.ctx.exitCode, EXIT_UNITY)
    // The message goes out as Unity wrote it — an embedded line break, trailing spaces
    // and all; a dump line keeps its indentation and loses its trailing whitespace (an
    // empty one stays an indented blank); an EMPTY message is an empty line — only a
    // missing one reads "Unknown error"
    assert.deepEqual(out.slice(0, 15), [
      'Script execution failed.',
      '',
      'Errors:',
      '  Line 12, Column 9: Object not found at path: Player/Missing  ',
      '  (did you mean Player/Model?)',
      '    Code: var c = GameObject.Find("Player/Missing");',
      '    UCMD.Runtime.ThrowHelper.ThrowNotFound()',
      '   at UCMD.Executor.Run()',
      '    Variables:',
      '      self = Player (id: -12)',
      '      name = "Player/Missing"',
      '      ',
      '  , Column 3: a column without a line',
      '  ',
      '  Unknown error',
    ])
    // the 200th output line is the last one shown; the other 7 are counted
    assert.equal(out[15], '')
    assert.equal(out[16], 'Hints:')
    assert.equal(out[17], '  [LAST_CREATED_OBJECTS] objects so far')
    assert.equal(out[18], '')
    assert.equal(out[19], 'Output (printed before the failure):')
    assert.equal(out[20 + 200], '  ... (+7 more output lines)')
    assert.equal(out[21 + 200], '')
    assert.equal(
      out[22 + 200],
      'Objects created/modified before the failure: 7 (last: Cube2, Cube3, Cube4 — the full list is in --json) [+2 creations not listed by the 200-entry budget]',
    )
    assert.equal(out.length, 23 + 200)
  } finally {
    h.close()
  }
})

test('a failed script with a single error object, and one that printed nothing', async () => {
  const print = async (result: unknown): Promise<string[]> => {
    const h = await makeHarness()
    try {
      printScriptResult(h.ctx, okFrame(result))
      return lines(h)
    } finally {
      h.close()
    }
  }
  assert.deepEqual(await print({ success: false, error: { message: 'boom' } }), ['Script execution failed.', '', 'Errors:', '  boom'])
  assert.deepEqual(await print({ success: false, errors: [] }), ['Script execution failed.'])
  assert.deepEqual(await print({ success: false }), ['Script execution failed.'])
  assert.deepEqual(await print({ success: false, data: { output: [], objects: [] } }), ['Script execution failed.'])
  // an empty errors array is not fallen back to a single error object
  assert.deepEqual(await print({ success: false, errors: [], error: { message: 'ignored' } }), ['Script execution failed.'])
})

test('under --json a script-level failure is the lifted envelope with exit code 1, a success the frame as it came', async () => {
  const h = await makeHarness({ json: true })
  try {
    printScriptResult(h.ctx, okFrame({ success: false, errors: [{ line: 3, message: 'nope' }] }))
    assert.equal(h.ctx.exitCode, EXIT_UNITY)
    assert.match(h.stdout(), /^\{"id":"<ID>","success":false,"error":\{"message":"nope","type":"unity"/)
    const g = await makeHarness({ json: true })
    try {
      const frame = okFrame({ success: true, data: { output: ['ok'] } })
      printScriptResult(g.ctx, frame)
      assert.equal(g.stdout(), `${frame}\n`)
      assert.equal(g.ctx.exitCode, 0)
    } finally {
      g.close()
    }
  } finally {
    h.close()
  }
})

// ── get_logs ───────────────────────────────────────────────────────────────────

test('get_logs: the level indicator — the usual levels named, any other shortened to three letters', () => {
  assert.equal(levelIndicator('Error'), '[ERR]')
  assert.equal(levelIndicator('ERROR'), '[ERR]')
  assert.equal(levelIndicator('warning'), '[WRN]')
  assert.equal(levelIndicator('Warn'), '[WRN]')
  assert.equal(levelIndicator('info'), '[INF]')
  assert.equal(levelIndicator('Debug'), '[DBG]')
  // Unity's own remaining levels
  assert.equal(levelIndicator('Log'), '[LOG]')
  assert.equal(levelIndicator('Assert'), '[ASS]')
  assert.equal(levelIndicator('Exception'), '[EXC]')
  assert.equal(levelIndicator('custom'), '[CUS]')
  // cut in UTF-16 units, as .NET's string does: the pair is two, so three reach the letter after it
  assert.equal(levelIndicator('\u{10428}A'), '[\u{10400}A]')
  // the invariant culture's casing is the one-to-one mapping: ß is not SS, ﬁ is not FI
  assert.equal(levelIndicator('\u00DF'), '[\u00DF]')
  assert.equal(levelIndicator('\uFB01x'), '[\uFB01X]')
  assert.equal(levelIndicator('\u017F'), '[S]')
  // an empty level is an empty bracket pair
  assert.equal(levelIndicator(''), '[]')
})

// ── execute_stdin ──────────────────────────────────────────────────────────────

test('execute_stdin: an interactive terminal is refused without reading it', async () => {
  const h = await makeHarness({ interactiveStdin: true })
  try {
    await executeStdinCommand.execute([], h.ctx)
    assert.equal(
      h.stderrLines()[0],
      "Error: execute_stdin reads piped stdin, but stdin is an interactive terminal. "
        + "Pipe the code instead (e.g. 'Get-Content -Raw code.ucmd | unity_use execute_stdin') "
        + "or use 'execute_code --code-b64'.",
    )
  } finally {
    h.close()
  }
})

test('execute_stdin: nothing piped, or only whitespace, is "empty"', async () => {
  for (const stdin of ['', '  \n\t\u0085']) {
    const h = await makeHarness({ stdin })
    try {
      await executeStdinCommand.execute([], h.ctx)
      assert.deepEqual(h.stderrLines(), ['Error: stdin was empty — nothing to execute'])
    } finally {
      h.close()
    }
  }
})
