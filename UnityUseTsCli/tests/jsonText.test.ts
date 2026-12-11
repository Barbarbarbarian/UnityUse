/** The expected strings below were written down from what System.Text.Json actually
 * prints on the .NET runtime the C# engine bundles, not from its documentation —
 * throwaway `dotnet run` probes, and tests/probes/RelaxedEscapes.probe.cs for the
 * relaxed path's table. Any change to jsonText.ts must keep them byte-exact. */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { INCOMPLETE_UTF16_MESSAGE, RawNumber, stringifyJson } from '../src/jsonText.ts'

test('default encoder: HTML-sensitive ASCII is escaped as upper-case \\uXXXX, including the double quote', () => {
  assert.equal(
    stringifyJson(` !"#$%&'()*+,-.<=>?\`\\`),
    `" !\\u0022#$%\\u0026\\u0027()*\\u002B,-.\\u003C=\\u003E?\\u0060\\\\"`,
  )
})

test('default encoder: every non-ASCII code unit is escaped on its own, surrogate pairs included', () => {
  assert.equal(
    stringifyJson({ s: 'é—😀\u2028' }),
    '{\n  "s": "\\u00E9\\u2014\\uD83D\\uDE00\\u2028"\n}',
  )
})

test('relaxed path: HTML-sensitive ASCII and ordinary non-ASCII stay raw', () => {
  assert.equal(stringifyJson(` !"#$%&'()*+,-.<=>?\`\\é—中文`, 'relaxed'), `" !\\"#$%&'()*+,-.<=>?\`\\\\é—中文"`)
  // Format characters (a zero-width space here), combining marks and variation selectors are left alone too
  assert.equal(stringifyJson('\u200B\u200D\u0301\uFE00\u00AD', 'relaxed'), `"\u200B\u200D\u0301\uFE00\u00AD"`)
})

test('relaxed path: separators, the invisible format characters, private-use and unassigned code points are still escaped', () => {
  // Line/paragraph separators, NEL, the Unicode spaces other than U+0020, the BOM
  assert.equal(stringifyJson('\u2028\u2029\u0085\u00A0\u2000\u2009\u202F\u3000\uFEFF', 'relaxed'), `"\\u2028\\u2029\\u0085\\u00A0\\u2000\\u2009\\u202F\\u3000\\uFEFF"`)
  // Private use, and code points unassigned in the runtime's Unicode tables
  assert.equal(stringifyJson('\uE000\uF8FF\u0378\uFFFF', 'relaxed'), `"\\uE000\\uF8FF\\u0378\\uFFFF"`)
})

test('relaxed path: a character outside the BMP is always escaped, as its surrogate pair', () => {
  assert.equal(stringifyJson('x😀y 𝄀', 'relaxed'), `"x\\uD83D\\uDE00y \\uD834\\uDD00"`)
})

test('both encoders: control characters use the short forms where JSON has them, DEL included', () => {
  const controls = '\u0000\u0001\u0008\u000B\u000C\u001F\u007F\n\r\t'
  for (const encoder of ['default', 'relaxed'] as const) {
    assert.equal(stringifyJson(controls, encoder), `"\\u0000\\u0001\\b\\u000B\\f\\u001F\\u007F\\n\\r\\t"`)
  }
})

test('a lone surrogate: the default encoder writes the escape \\uFFFD, the relaxed path refuses it', () => {
  assert.equal(stringifyJson(`a\uD83Db`), `"a\\uFFFDb"`)
  for (const lone of [`a\uD83Db`, `a\uDE00b`]) {
    assert.throws(() => stringifyJson(lone, 'relaxed'), (error: unknown) => error instanceof TypeError && error.message === INCOMPLETE_UTF16_MESSAGE)
  }
})

test('layout: two-space indentation, empty containers inline, keys in insertion order', () => {
  const value = { id: null, success: false, error: { message: 'm', type: 'cli', exit_code: 2, retryable: false }, _reminder: null }
  assert.equal(stringifyJson(value), JSON.stringify(value, null, 2))
  assert.equal(stringifyJson([]), '[]')
  assert.equal(stringifyJson({}), '{}')
  assert.equal(stringifyJson([[], {}, [1, { a: [] }]]), JSON.stringify([[], {}, [1, { a: [] }]], null, 2))
})

test('wire numbers survive a rewrite exactly as they were written', () => {
  // System.Text.Json's JsonElement.WriteTo kept every one of these tokens verbatim.
  const wire = {
    a: new RawNumber('1.0'),
    b: new RawNumber('1E+05'),
    c: new RawNumber('12345678901234567890'),
    d: new RawNumber('0.1'),
    e: new RawNumber('-0'),
    f: new RawNumber('1.5e300'),
    g: new RawNumber('103.123456789012345'),
    h: [] as never[],
    i: {},
    j: [new RawNumber('1'), new RawNumber('2')],
    k: { x: null, y: true },
    l: 'x',
    m: [[]],
    n: [{}],
    o: new RawNumber('1e-7'),
    p: new RawNumber('2E0'),
  }
  assert.equal(
    stringifyJson(wire, 'relaxed'),
    [
      '{',
      '  "a": 1.0,',
      '  "b": 1E+05,',
      '  "c": 12345678901234567890,',
      '  "d": 0.1,',
      '  "e": -0,',
      '  "f": 1.5e300,',
      '  "g": 103.123456789012345,',
      '  "h": [],',
      '  "i": {},',
      '  "j": [',
      '    1,',
      '    2',
      '  ],',
      '  "k": {',
      '    "x": null,',
      '    "y": true',
      '  },',
      '  "l": "x",',
      '  "m": [',
      '    []',
      '  ],',
      '  "n": [',
      '    {}',
      '  ],',
      '  "o": 1e-7,',
      '  "p": 2E0',
      '}',
    ].join('\n'),
  )
})

test('this side\'s own numbers are written the .NET way and undefined means absent', () => {
  assert.equal(stringifyJson({ code: 0, ratio: 0.5, skip: undefined }), '{\n  "code": 0,\n  "ratio": 0.5\n}')
  // .NET switches to scientific notation at other thresholds than JavaScript, and keeps a negative zero
  assert.equal(stringifyJson([1e21, 1e-5, -0, 0.1 + 0.2, 1e16]), '[\n  1E+21,\n  1E-05,\n  -0,\n  0.30000000000000004,\n  10000000000000000\n]')
  assert.throws(() => stringifyJson(Number.NaN), TypeError)
})
