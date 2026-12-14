/** Copies the embedded documentation next to the bundle, as `dist/references/` — the
 * `workflow` / `script_ref` / `usl_ref` commands read it from there (the C# engine
 * carries the same files as resources). The build runs this after tsdown; a skill
 * ships the folder together with the bundle.
 *
 *   node scripts/copy-references.mjs
 */

import { cpSync, rmSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

const source = fileURLToPath(new URL('../../Docs/Embedded/', import.meta.url))
const target = fileURLToPath(new URL('../dist/references/', import.meta.url))

rmSync(target, { recursive: true, force: true })
for (const kind of ['workflow', 'script_ref', 'usl_ref']) {
  cpSync(`${source}${kind}/`, `${target}${kind}/`, { recursive: true })
}
console.log(`copied Docs/Embedded -> ${target}`)
