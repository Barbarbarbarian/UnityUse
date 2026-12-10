/** `localRoundTrip` must reproduce .NET's "o" format: the C# clients stamp
 * `sentAt` and Unity envelopes with `DateTime.Now.ToString("o")`, and stamps
 * copied out of either client feed the other's `--since` unchanged. */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { localRoundTrip } from '../src/core/time.ts'

/** `±hh:mm` for a local Date, from the same source the function uses. */
function offsetOf(date: Date): string {
  const minutes = -date.getTimezoneOffset()
  const sign = minutes >= 0 ? '+' : '-'
  const pad = (value: number): string => String(value).padStart(2, '0')
  return `${sign}${pad(Math.floor(Math.abs(minutes) / 60))}:${pad(Math.abs(minutes) % 60)}`
}

test('localRoundTrip prints local time with 7 fractional digits and an explicit offset', () => {
  const date = new Date(2026, 11, 10, 19, 7, 0, 123) // December 10, local time
  assert.equal(localRoundTrip(date), `2026-12-10T19:07:00.1230000${offsetOf(date)}`)
})

test('localRoundTrip pads every field and zeroes the sub-millisecond ticks', () => {
  const date = new Date(2026, 0, 3, 4, 5, 6, 7)
  assert.equal(localRoundTrip(date), `2026-01-03T04:05:06.0070000${offsetOf(date)}`)
})

test('localRoundTrip defaults to now, on the local clock', () => {
  const before = Date.now()
  const stamp = localRoundTrip()
  const after = Date.now()
  const parsed = new Date(stamp).getTime()
  assert.ok(parsed >= before - 1 && parsed <= after + 1, `${stamp} should parse back to the current instant`)
})
