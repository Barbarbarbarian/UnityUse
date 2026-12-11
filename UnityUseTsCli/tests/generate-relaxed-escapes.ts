/** Writes src/relaxedEscapes.ts from the output of tests/probes/RelaxedEscapes.probe.cs.
 *
 *   dotnet run tests/probes/RelaxedEscapes.probe.cs | node tests/generate-relaxed-escapes.ts
 *
 * Run it from the UnityUseTsCli directory, on the .NET runtime the C# engine bundles. */

import { readFileSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'

const rangeLine = /^range ([0-9A-F]{4})-([0-9A-F]{4})$/
const ranges: [number, number][] = readFileSync(0, 'utf-8')
  .split(/\r?\n/)
  .map((line) => rangeLine.exec(line))
  .filter((match): match is RegExpExecArray => match !== null)
  .map((match) => [Number.parseInt(match[1]!, 16), Number.parseInt(match[2]!, 16)])
if (ranges.length === 0) {
  console.error('no "range XXXX-XXXX" lines on stdin — pipe the probe output into this script')
  process.exit(2)
}

const hex = (value: number): string => `0x${value.toString(16)}`
const rows: string[] = []
for (let at = 0; at < ranges.length; at += 6) rows.push(`  ${ranges.slice(at, at + 6).map(([first, last]) => `[${hex(first)}, ${hex(last)}]`).join(', ')},`)

const header = readFileSync(join(import.meta.dirname, 'relaxed-escapes.header.txt'), 'utf-8')
const output = `${header}export const RELAXED_ESCAPED: readonly (readonly [number, number])[] = [
${rows.join('\n')}
]
`
writeFileSync(join(import.meta.dirname, '..', 'src', 'relaxedEscapes.ts'), output)
console.log(`wrote src/relaxedEscapes.ts: ${ranges.length} ranges`)
