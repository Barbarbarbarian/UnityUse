/** The expected strings below were read off the .NET runtime the C# engine bundles
 * with throwaway `dotnet run` probes, not from its documentation. Two rules that
 * are easy to get wrong and are therefore pinned separately:
 *
 *   - "F1"/"F2"/… round the EXACT binary value, halfway to even (1.25 → "1.2"),
 *     and never turn to scientific notation
 *   - "0.#"/"0.0##" first shorten to 15 significant digits (7 for a single) and
 *     then round halfway AWAY from zero (1.25 → "1.3") */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { formatCustom, formatDouble, formatFixed, formatSingle, roundBankers } from '../src/dotnetNumber.ts'

test('double.ToString(): shortest round-trip digits, fixed-point up to 16 integer digits, scientific outside', () => {
  assert.equal(formatDouble(12.5), '12.5')
  assert.equal(formatDouble(100), '100')
  assert.equal(formatDouble(1e15), '1000000000000000')
  assert.equal(formatDouble(1e16), '10000000000000000')
  assert.equal(formatDouble(1e17), '1E+17')
  assert.equal(formatDouble(1e21), '1E+21')
  assert.equal(formatDouble(1e100), '1E+100')
  assert.equal(formatDouble(1e-4), '0.0001')
  assert.equal(formatDouble(1e-5), '1E-05')
  assert.equal(formatDouble(1.5e-7), '1.5E-07')
  assert.equal(formatDouble(-1.25e-6), '-1.25E-06')
  assert.equal(formatDouble(9.999999999999999e-5), '9.999999999999999E-05')
  assert.equal(formatDouble(5e-324), '5E-324')
  assert.equal(formatDouble(1.7976931348623157e308), '1.7976931348623157E+308')
  assert.equal(formatDouble(123456789.12345679), '123456789.12345679')
  assert.equal(formatDouble(1 / 3), '0.3333333333333333')
  assert.equal(formatDouble(0.1 + 0.2), '0.30000000000000004')
  assert.equal(formatDouble(98765432109876540), '98765432109876540')
  assert.equal(formatDouble(1234567890123456), '1234567890123456')
})

test('double.ToString(): negative zero keeps its sign', () => {
  assert.equal(formatDouble(-0), '-0')
  assert.equal(formatDouble(0), '0')
})

test('float.ToString(): at most 9 significant digits, scientific from 9 integer digits on', () => {
  assert.equal(formatSingle(12.5), '12.5')
  assert.equal(formatSingle(1 / 3), '0.33333334')
  assert.equal(formatSingle(123456.78), '123456.78')
  assert.equal(formatSingle(16777216), '16777216')
  assert.equal(formatSingle(16777216 * 3), '50331650')
  assert.equal(formatSingle(123456780), '123456780')
  assert.equal(formatSingle(1e8), '100000000')
  assert.equal(formatSingle(1e9), '1E+09')
  assert.equal(formatSingle(1e14), '1E+14')
  assert.equal(formatSingle(1e-5), '1E-05')
})

test('"F" formats round the exact binary value, halfway to even', () => {
  const f1 = (value: number): string => formatFixed(value, 1)
  assert.equal(f1(1), '1.0')
  assert.equal(f1(1.25), '1.2')
  assert.equal(f1(1.5), '1.5')
  assert.equal(f1(2.5), '2.5')
  assert.equal(f1(0.125), '0.1')
  assert.equal(f1(0.5), '0.5')
  assert.equal(f1(-2.5), '-2.5')
  assert.equal(f1(-0.125), '-0.1')
  assert.equal(f1(1234.5678), '1234.6')
  assert.equal(f1(123456789.12345679), '123456789.1')
  // Past 15 significant digits the "F" formats do not shorten first
  assert.equal(f1(1e16 + 2.5), '10000000000000002.0')
  assert.equal(f1(123456789012345.25), '123456789012345.2')
})

test('"F" formats: the digits below the midpoint decide, not the short decimal spelling', () => {
  assert.equal(formatFixed(2.675, 2), '2.67') // stored as 2.67499999999999982
  assert.equal(formatFixed(1.005, 2), '1.00')
  assert.equal(formatFixed(1.045, 2), '1.04')
  assert.equal(formatFixed(8.835, 2), '8.84')
  assert.equal(formatFixed(2.345, 2), '2.35')
  assert.equal(formatFixed(0.135, 2), '0.14')
  assert.equal(formatFixed(0.375, 2), '0.38') // an exact tie goes to the even digit
  assert.equal(formatFixed(0.125, 2), '0.12')
  assert.equal(formatFixed(999999999999999.9, 2), '999999999999999.88')
})

test('"F" formats: trailing zeros always, never scientific, a negative result keeps its sign', () => {
  assert.equal(formatFixed(1e21, 2), '1000000000000000000000.00')
  assert.equal(formatFixed(1e-7, 1), '0.0')
  assert.equal(formatFixed(-1e-7, 1), '-0.0')
  assert.equal(formatFixed(-0.001, 2), '-0.00')
  assert.equal(formatFixed(-0, 1), '-0.0')
  assert.equal(formatFixed(0, 1), '0.0')
})

test('"F0" is Math.Round to even, printed — including "-0"', () => {
  assert.equal(formatFixed(1.25, 0), '1')
  assert.equal(formatFixed(2.5, 0), '2')
  assert.equal(formatFixed(3.5, 0), '4')
  assert.equal(formatFixed(0.5, 0), '0')
  assert.equal(formatFixed(1.5, 0), '2')
  assert.equal(formatFixed(-2.5, 0), '-2')
  assert.equal(formatFixed(-0.125, 0), '-0')
  assert.equal(formatFixed(2.675, 0), '3')
  assert.equal(formatFixed(1e16 + 2.5, 0), '10000000000000002')
})

test('"F" formats on a single: the same rule on the single value (click_ui prints a coordinate with F0)', () => {
  assert.equal(formatFixed(Math.fround(0.35), 1), '0.3')
  assert.equal(formatFixed(Math.fround(0.15), 1), '0.2')
  assert.equal(formatFixed(Math.fround(0.45), 1), '0.4')
  assert.equal(formatFixed(Math.fround(2.675), 2), '2.67')
  assert.equal(formatFixed(Math.fround(9.985), 3), '9.985')
  assert.equal(formatFixed(Math.fround(123456789), 0), '123456792')
  assert.equal(formatFixed(16777217.5, 0), '16777218')
  assert.equal(formatFixed(2.5, 0), '2')
  assert.equal(formatFixed(3.5, 0), '4')
})

test('the await_log seconds: milliseconds over 1000, one decimal', () => {
  assert.equal(formatFixed(1234.5678 / 1000, 1), '1.2')
  assert.equal(formatFixed(0.04 / 1000, 1), '0.0')
  assert.equal(formatFixed(2500 / 1000, 1), '2.5')
  assert.equal(formatFixed(3500 / 1000, 1), '3.5')
  assert.equal(formatFixed(0.25, 1), '0.2')
})

test('custom "0.#": up to one decimal, shortened to 15 digits first, halfway away from zero', () => {
  const format = (value: number): string => formatCustom(value, 0, 1)
  assert.equal(format(1), '1')
  assert.equal(format(12), '12')
  assert.equal(format(100), '100')
  assert.equal(format(1.5), '1.5')
  assert.equal(format(1.25), '1.3')
  assert.equal(format(-3.75), '-3.8')
  assert.equal(format(0), '0')
  assert.equal(format(0.001), '0')
  assert.equal(format(1234.5678), '1234.6')
  assert.equal(format(2.675), '2.7')
  assert.equal(format(0.9999999999999999), '1')
  assert.equal(format(999999999999999.9), '1000000000000000')
  assert.equal(format(1e16 + 2.5), '10000000000000000')
  assert.equal(format(-1e-7), '-0')
  assert.equal(format(-0), '-0')
})

test('custom "0.0##": one to three decimals', () => {
  const format = (value: number): string => formatCustom(value, 1, 3)
  assert.equal(format(1), '1.0')
  assert.equal(format(12), '12.0')
  assert.equal(format(100), '100.0')
  assert.equal(format(1.5), '1.5')
  assert.equal(format(1.25), '1.25')
  assert.equal(format(-3.75), '-3.75')
  assert.equal(format(0), '0.0')
  assert.equal(format(0.001), '0.001')
  assert.equal(format(1234.5678), '1234.568')
  assert.equal(format(123456789.12345679), '123456789.123')
  assert.equal(format(0.9999999999999999), '1.0')
  assert.equal(format(999999999999999.9), '1000000000000000.0')
  assert.equal(format(1e21), '1000000000000000000000.0')
  assert.equal(format(1e-7), '0.0')
  assert.equal(format(-1e-7), '-0.0')
})

test('custom formats at two decimals: the shortened value is what rounds (so 2.675 → 2.68)', () => {
  const format = (value: number): string => formatCustom(value, 2, 2)
  assert.equal(format(0.125), '0.13')
  assert.equal(format(0.135), '0.14')
  assert.equal(format(1.005), '1.01')
  assert.equal(format(1.045), '1.05')
  assert.equal(format(2.345), '2.35')
  assert.equal(format(8.835), '8.84')
  assert.equal(format(2.675), '2.68')
  assert.equal(format(-0.125), '-0.13')
  assert.equal(format(0.5), '0.50')
  assert.equal(format(1e16 + 2.5), '10000000000000000.00')
  assert.equal(format(123456789012345.25), '123456789012345.00')
})

test('custom formats on a single shorten to 7 digits first', () => {
  assert.equal(formatCustom(Math.fround(0.35), 0, 1, true), '0.4')
  assert.equal(formatCustom(Math.fround(2.675), 0, 1, true), '2.7')
  assert.equal(formatCustom(Math.fround(0.15), 0, 1, true), '0.2')
  assert.equal(formatCustom(Math.fround(0.45), 0, 1, true), '0.5')
  assert.equal(formatCustom(Math.fround(1.15), 0, 1, true), '1.2')
  assert.equal(formatCustom(Math.fround(9.985), 0, 1, true), '10')
  assert.equal(formatCustom(Math.fround(123456789), 0, 1, true), '123456800')
  assert.equal(formatCustom(Math.fround(0.125), 0, 1, true), '0.1')
})

test('Math.Round: halfway to even', () => {
  assert.equal(roundBankers(2.5), 2)
  assert.equal(roundBankers(3.5), 4)
  assert.equal(roundBankers(-2.5), -2)
  assert.equal(roundBankers(0.1), 0)
  assert.equal(roundBankers(1234.5), 1234)
  assert.equal(roundBankers(1e16 + 2.5), 10000000000000002)
})
