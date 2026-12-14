/** Where the documentation commands read from, in order. Running from source, the
 * repository's own `Docs/Embedded` is the second root; the build replaces this module
 * with one that names the shipped `references/` alone (tsdown.config.ts). */

import { join } from 'node:path'
import { fileURLToPath } from 'node:url'

const here = fileURLToPath(new URL('.', import.meta.url))

export const DOC_ROOTS: readonly string[] = [join(here, 'references'), join(here, '..', '..', 'Docs', 'Embedded')]
