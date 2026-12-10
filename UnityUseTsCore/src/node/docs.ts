/** Markdown doc lookup across candidate roots — the file half of the
 * `script_ref` / `usl_ref` / `workflow` doc tools.
 *
 * The single source of that content is the repo's `Docs/Embedded/` (the same
 * files the C# binaries embed as resources). Each client ships its own copy
 * and passes its own root list; what to say when a section is missing is the
 * client's business — these helpers only answer "is the file there".
 *
 * Lives in `src/node/` (not `core/`) because it touches the filesystem —
 * the boundary test keeps `core/` runtime-free.
 */

import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'

/** Contents of the first existing `<root>/<kind>/<section>.md` across
 * `roots` (in order), `overview.md` when no section is given. Undefined when
 * no root has it. */
export function findDocFile(roots: readonly string[], kind: string, section: string | undefined): string | undefined {
  const file = `${section ?? 'overview'}.md`
  for (const root of roots) {
    try {
      return readFileSync(join(root, kind, file), 'utf-8')
    } catch {
      // try the next root
    }
  }
  return undefined
}

/** Section names (file stems besides `overview`) offered by the first root
 * that has the `kind` directory, sorted; undefined when no root has it. */
export function listDocSections(roots: readonly string[], kind: string): string[] | undefined {
  for (const root of roots) {
    let entries: string[]
    try {
      entries = readdirSync(join(root, kind))
    } catch {
      continue
    }
    return entries
      .filter((name) => name.endsWith('.md') && name !== 'overview.md')
      .map((name) => name.slice(0, -3))
      .sort()
  }
  return undefined
}
