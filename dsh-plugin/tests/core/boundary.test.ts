/** Boundary guard: `src/core/` must stay extractable.
 *
 * core/ may import only within core/ — no Node builtins, no DSH packages,
 * and never the DSH or Node halves. If this test fails, the core has grown a
 * dependency that would block extracting it into a standalone client package.
 */

import assert from 'node:assert/strict'
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { test } from 'node:test'

const CORE_DIR = join(import.meta.dirname, '../../src/core')

const FORBIDDEN: RegExp[] = [
  /from\s+['"]node:/,               // Node builtins
  /@deepseek-ai\//,                 // DSH framework
  /from\s+['"]\.\.\/dsh\//,         // DSH half (upward, out of core)
  /from\s+['"]\.\.\/node\//,        // Node half (upward, out of core)
]

const tsFiles = (dir: string): string[] =>
  readdirSync(dir, { recursive: true })
    .map(String)
    .filter((name) => name.endsWith('.ts'))
    .map((name) => join(dir, name))

test('core/ imports stay inside the extractable boundary', () => {
  const violations: string[] = []
  for (const file of tsFiles(CORE_DIR)) {
    const source = readFileSync(file, 'utf-8')
    for (const pattern of FORBIDDEN) {
      if (pattern.test(source)) violations.push(`${file}: matches ${pattern}`)
    }
  }
  assert.deepEqual(violations, [])
})

test('the DSH half never imports from the Node half directly', () => {
  const source = readFileSync(join(import.meta.dirname, '../../src/dsh/index.ts'), 'utf-8')
  assert.match(source, /from\s+['"]\.\.\/node\/transport\.ts['"]/) // allowed: dsh → node
  assert.doesNotMatch(source, /from\s+['"].*\/dsh\/.*['"]/) // nothing imports back into dsh/
})
