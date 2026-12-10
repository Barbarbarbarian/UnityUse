/** Re-shoots what this engine takes from the C# engine:
 *
 *   node tests/record-golden.ts <path-to-UnityUse.exe>      (relative to the current directory)
 *
 *  - tests/golden/<id>.json — stdout / stderr / exit code of every golden-cases.ts
 *    case, as UnityUse.exe produced them in a fresh directory
 *  - src/command-details.json — the long text `help <command>` prints for each
 *    command of the frozen surface
 *
 * Run it after the C# CLI's behavior or help text changes, review the resulting
 * git diff like any other contract change, and commit both together. Never
 * hand-edit the outputs.
 */

import { existsSync, mkdirSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { COMMAND_TABLE } from '../src/table.ts'
import { GOLDEN_CASES } from './golden-cases.ts'
import { GOLDEN_DIR, makeRunDir, recordWith, removeRunDir } from './golden.ts'

// Absolute: each case runs with a temp directory as its cwd, so a relative engine
// path (the way CI passes it, from the repo root) would resolve against that directory.
const engine = resolve(process.argv[2] ?? '')
if (process.argv[2] === undefined) {
  console.error('usage: node tests/record-golden.ts <path-to-UnityUse.exe>')
  process.exit(2)
}
if (!existsSync(engine)) {
  console.error(`engine not found: ${engine}`)
  process.exit(2)
}

mkdirSync(GOLDEN_DIR, { recursive: true })
for (const goldenCase of GOLDEN_CASES) {
  const dir = makeRunDir(goldenCase.files)
  try {
    const record = recordWith([engine], goldenCase, dir)
    writeFileSync(join(GOLDEN_DIR, `${goldenCase.id}.json`), `${JSON.stringify(record, null, 2)}\n`)
  } finally {
    removeRunDir(dir)
  }
}
console.log(`recorded ${GOLDEN_CASES.length} golden cases -> tests/golden`)

// The long help is everything after the "Details:" header, minus Console.WriteLine's final newline.
const details: Record<string, string> = {}
const dir = makeRunDir(undefined)
try {
  for (const { name } of COMMAND_TABLE) {
    const record = recordWith([engine], { id: `help-${name}`, argv: ['help', name] }, dir)
    const marker = 'Details:\n '
    const at = record.stdout.indexOf(marker)
    if (at >= 0) details[name] = record.stdout.slice(at + marker.length).replace(/\n$/, '')
  }
} finally {
  removeRunDir(dir)
}
const detailsPath = join(import.meta.dirname, '..', 'src', 'command-details.json')
writeFileSync(detailsPath, `${JSON.stringify(details, null, 2)}\n`)
console.log(`extracted help details for ${Object.keys(details).length} of ${COMMAND_TABLE.length} commands -> src/command-details.json`)
