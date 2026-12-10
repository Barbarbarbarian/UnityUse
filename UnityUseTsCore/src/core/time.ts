/** Local clock stamps in the C# round-trip format ("o": `2026-12-10T19:07:00.1234567+08:00`).
 *
 * UnityUseCore stamps a request's `sentAt` with `DateTime.Now.ToString("o")`
 * and every Unity envelope carries a `timestamp` in the same local-time basis.
 * Keeping one format across the C# and TypeScript clients means a stamp copied
 * out of either client's output feeds the other's `--since` unchanged.
 *
 * Runtime-agnostic: no Node, no DSH imports.
 */

/** Pad `value` to `width` digits with leading zeros. */
function pad(value: number, width: number): string {
  return String(Math.abs(value)).padStart(width, '0')
}

/** `date` in local time, formatted like .NET's "o" round-trip specifier
 * (7 fractional digits, explicit `±hh:mm` offset). Defaults to now. */
export function localRoundTrip(date: Date = new Date()): string {
  const offsetMinutes = -date.getTimezoneOffset()
  const sign = offsetMinutes >= 0 ? '+' : '-'
  // .NET prints ticks (100 ns), JavaScript only knows milliseconds — the
  // trailing four digits are always zero.
  const fraction = `${pad(date.getMilliseconds(), 3)}0000`
  return `${date.getFullYear()}-${pad(date.getMonth() + 1, 2)}-${pad(date.getDate(), 2)}`
    + `T${pad(date.getHours(), 2)}:${pad(date.getMinutes(), 2)}:${pad(date.getSeconds(), 2)}`
    + `.${fraction}${sign}${pad(Math.floor(Math.abs(offsetMinutes) / 60), 2)}:${pad(Math.abs(offsetMinutes) % 60, 2)}`
}
