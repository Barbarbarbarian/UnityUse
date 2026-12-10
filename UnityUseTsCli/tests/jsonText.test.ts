/** The expected strings below were written down from what System.Text.Json actually
 * prints (a throwaway `dotnet run` probe over the .NET runtime the C# engine ships with),
 * not from its documentation. Any change to jsonText.ts must keep them byte-exact. */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { RawNumber, stringifyJson } from '../src/jsonText.ts'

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

test('relaxed encoder: only the JSON-mandated escapes remain', () => {
  assert.equal(
    stringifyJson(` !"#$%&'()*+,-.<=>?\`\\é—😀\u2028\u0085\u00A0`, 'relaxed'),
    `" !\\"#$%&'()*+,-.<=>?\`\\\\é—😀\u2028\u0085\u00A0"`,
  )
})

test('both encoders: control characters use the short forms where JSON has them, DEL included', () => {
  const controls = '\u0000\u0001\u0008\u000B\u000C\u001F\u007F\n\r\t'
  for (const encoder of ['default', 'relaxed'] as const) {
    assert.equal(stringifyJson(controls, encoder), `"\\u0000\\u0001\\b\\u000B\\f\\u001F\\u007F\\n\\r\\t"`)
  }
})

test('both encoders: a lone surrogate is written as the escape \\uFFFD, never as itself', () => {
  assert.equal(stringifyJson(`a\uD83Db`), `"a\\uFFFDb"`)
  assert.equal(stringifyJson(`a\uD83Db`, 'relaxed'), `"a\\uFFFDb"`)
  assert.equal(stringifyJson(`a\uDE00b`, 'relaxed'), `"a\\uFFFDb"`)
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

test('this side\'s own numbers are written the short way and undefined means absent', () => {
  assert.equal(stringifyJson({ code: 0, ratio: 0.5, skip: undefined }), '{\n  "code": 0,\n  "ratio": 0.5\n}')
  assert.throws(() => stringifyJson(Number.NaN), TypeError)
})
