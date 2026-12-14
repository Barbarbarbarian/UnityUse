/** The expected values below were read off the .NET runtime the C# engine bundles
 * (throwaway `dotnet run` probes): which characters char.IsWhiteSpace takes, which
 * timestamps DateTime.TryParse accepts, and what Convert.FromBase64String does with
 * the payloads a copy-paste or a typo produces. */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { decodeBase64 } from '../src/commands/execute_code.ts'
import { dotnetTrim, dotnetTrimEnd, isDotNetWhiteSpace, isNullOrWhiteSpace, tryParseTimestamp } from '../src/dotnetText.ts'

test('char.IsWhiteSpace: the .NET set, which differs from JavaScript\'s \\s at both ends', () => {
  // JavaScript's \s misses this one
  assert.equal(/\s/.test('\u0085'), false)
  assert.equal(isDotNetWhiteSpace(0x85), true)
  // and takes this one, which .NET does not
  assert.equal(/\s/.test('\uFEFF'), true)
  assert.equal(isDotNetWhiteSpace(0xfeff), false)
  for (const code of [0x09, 0x0a, 0x0b, 0x0c, 0x0d, 0x20, 0xa0, 0x1680, 0x2000, 0x200a, 0x2028, 0x2029, 0x202f, 0x205f, 0x3000]) {
    assert.equal(isDotNetWhiteSpace(code), true, `U+${code.toString(16)}`)
  }
  for (const code of [0x00, 0x08, 0x1f, 0x7f, 0x200b, 0x2060, 0x00a1]) {
    assert.equal(isDotNetWhiteSpace(code), false, `U+${code.toString(16)}`)
  }
})

test('Trim / TrimEnd / IsNullOrWhiteSpace follow that set', () => {
  assert.equal(dotnetTrim(' \t\u0085x\u00a0\r\n'), 'x')
  // a byte-order mark is not whitespace to .NET
  assert.equal(dotnetTrim('\uFEFFx'), '\uFEFFx')
  assert.equal(dotnetTrimEnd('var a = 1  \r\n'), 'var a = 1')
  assert.equal(isNullOrWhiteSpace(null), true)
  assert.equal(isNullOrWhiteSpace(undefined), true)
  assert.equal(isNullOrWhiteSpace(''), true)
  assert.equal(isNullOrWhiteSpace(' \u0085\u3000'), true)
  assert.equal(isNullOrWhiteSpace('\uFEFF'), false)
  assert.equal(isNullOrWhiteSpace(' x '), false)
})

test('ISO 8601 timestamps parse, to the tick', () => {
  // two timestamps that differ only in the seventh fractional digit are two instants
  const a = tryParseTimestamp('2026-10-30T11:29:48.5566864+08:00')
  const b = tryParseTimestamp('2026-10-30T11:29:48.5566863+08:00')
  assert.ok(a !== null && b !== null)
  assert.equal(a - b, 1n)
  // an offset is applied: the same instant reads the same in any offset
  assert.equal(tryParseTimestamp('2026-10-30T11:29:48+08:00'), tryParseTimestamp('2026-10-30T03:29:48Z'))
  assert.equal(tryParseTimestamp('2026-10-30T03:29:48Z'), tryParseTimestamp('2026-10-30t03:29:48z'))
  // without an offset it is wall-clock time, whatever the machine's zone
  assert.equal(tryParseTimestamp('2026-10-30T11:29:48'), tryParseTimestamp('2026-10-30 11:29:48'))
  assert.equal(tryParseTimestamp(' 2026-10-30T00:00:00 '), tryParseTimestamp('2026-10-30'))
  assert.equal(tryParseTimestamp('2026-10'), tryParseTimestamp('2026-10-01'))
  assert.equal(tryParseTimestamp('2026-10-30T11:29'), tryParseTimestamp('2026-10-30T11:29:00'))
  assert.equal(tryParseTimestamp('2026-10-30T11:29:48.1+08:00'), tryParseTimestamp('2026-10-30T11:29:48.1000000+08:00'))
  assert.equal(tryParseTimestamp('2026-10-30T11:29:48.9999999-00:00'), tryParseTimestamp('2026-10-30T11:29:48.9999999Z'))
  assert.ok(tryParseTimestamp('0001-01-01T00:00:00') !== null)
  assert.ok(tryParseTimestamp('9999-12-31T23:59:59') !== null)
  assert.ok(tryParseTimestamp('2024-02-29T12:00:00') !== null)
  assert.ok(tryParseTimestamp('2026-10-30T11:29:48+14:00') !== null)
  // What is held is the machine's wall clock at the instant (a timestamp with an
  // offset is converted, one without is taken as it stands) — the same number for
  // an instant however it was written, in any time zone
  const instant = new Date(Date.parse('2026-10-30T03:29:48Z'))
  const pad = (n: number): string => String(n).padStart(2, '0')
  const localWallClock = `${instant.getFullYear()}-${pad(instant.getMonth() + 1)}-${pad(instant.getDate())}T${pad(instant.getHours())}:${pad(instant.getMinutes())}:${pad(instant.getSeconds())}`
  assert.equal(tryParseTimestamp(localWallClock), tryParseTimestamp('2026-10-30T03:29:48Z'))
})

test('what DateTime.TryParse refuses, this refuses — and the culture formats it also takes are not ISO 8601', () => {
  for (const text of [
    '2026-13-45T00:00:00',
    '2026-02-30T00:00:00',
    '2023-02-29T00:00:00',
    '2026-10-30T24:00:00',
    '2026-10-30T23:59:60',
    '2026-10-30T25:00:00',
    '2026-10-30T11',
    '2026-10-30T11:29:48.-5+08:00',
    '2026-10-30T11:29:48.9999999+99:00',
    '2026-10-30T11:29:48+14:01',
    '10000-01-01',
    '0000-01-01',
    '20261030T112948',
    'yesterday',
    '',
    '2026-10-30T11:29:48+0800',
    // parsed by DateTime.TryParse under a culture — not here
    '10/30/2026',
    'Oct 30, 2026',
    '26-10-30',
    '2026',
  ]) {
    assert.equal(tryParseTimestamp(text), null, text)
  }
})

test('--code-b64: valid payloads decode, whitespace included', () => {
  assert.equal(decodeBase64(''), '')
  assert.equal(decodeBase64('Zg=='), 'f')
  assert.equal(decodeBase64('Zm8='), 'fo')
  assert.equal(decodeBase64('Zm9v'), 'foo')
  assert.equal(decodeBase64('Zm9vYmFy'), 'foobar')
  assert.equal(decodeBase64('8J+YgA=='), '😀')
  // line wraps and spaces are what copy-paste leaves behind
  assert.equal(decodeBase64('Zm9v\nYmFy'), 'foobar')
  assert.equal(decodeBase64('Z m 9 v'), 'foo')
  assert.equal(decodeBase64('\tZm9v\r\nYmFy '), 'foobar')
  assert.equal(decodeBase64('Z\u00A0g=='), 'f')
  assert.equal(decodeBase64('\u3000Zg=='), 'f')
  // the C# engine does not check that the bits before the padding are zero
  assert.equal(decodeBase64('Zm9='), 'fo')
  // an invalid UTF-8 sequence becomes U+FFFD, one per maximal subpart, as .NET decodes it
  assert.equal(decodeBase64('ABCD'), '\u0000\u0010\uFFFD')
  assert.equal(decodeBase64('4oI='), '\uFFFD') // E2 82: a cut-off 3-byte sequence
  assert.equal(decodeBase64('8J+Y'), '\uFFFD') // F0 9F 98: a cut-off 4-byte sequence
  assert.equal(decodeBase64('7aCA'), '\uFFFD\uFFFD\uFFFD') // ED A0 80: a surrogate
  assert.equal(decodeBase64('4oKs4oI='), '\u20AC\uFFFD')
  assert.equal(decodeBase64('w6I='), '\u00E2') // C3 A2 is simply "â"
})

test('--code-b64: everything else is refused — one padding too many, padding anywhere but the end, a length off four, a character outside the alphabet', () => {
  for (const payload of [
    'A', 'AB', 'ABC', 'ABCDE', 'A===', '====', 'A=B=', 'AB=C', 'ABCD=', '=', '==', 'Zm9v=', 'ZQ=A', '====ABCD',
    'AA==AA==', 'AA=A', 'Zg==Zg==', 'AA===', 'AA=A=', 'A===A', 'Zm9vY', 'Zm9vYm', 'Zm9vYmF', 'Zm9vYmFyZ',
    '_-__', 'Zm\u00E9v', 'Zg\u200B==',
  ]) {
    assert.equal(decodeBase64(payload), null, payload)
  }
})
