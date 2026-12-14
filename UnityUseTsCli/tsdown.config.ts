import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { normalize } from 'node:path'
import { fileURLToPath } from 'node:url'
import type { Plugin } from 'rolldown'
import { defineConfig } from 'tsdown'

const packageVersion: string = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf-8')).version

// One self-contained ESM file. A skill package ships it on its own: nothing to
// install next to it, and no runtime newer than long-term-support Node required.
export default defineConfig([
  {
    entry: { UnityUse: 'src/main.ts' },
    outDir: 'dist',
    platform: 'node',
    target: 'node18',
    format: 'esm',
    dts: false,
    sourcemap: false,
    clean: true,
    outExtensions: () => ({ js: '.mjs' }),
    plugins: [stampBuildModules(packageVersion)],
  },
])

/** Replaces two modules while bundling.
 *
 * src/buildInfo.ts gets the real identity: `version` then reports the package
 * version and the commit the bundle was built from (the `.ts` suffix tells the two
 * engines apart in a bug report).
 *
 * src/docsRoots.ts loses its second root: from the bundle there is only the
 * `references/` folder that ships next to it, never a directory three levels up. */
function stampBuildModules(version: string): Plugin {
  const modulePath = (relative: string): string => normalize(fileURLToPath(new URL(relative, import.meta.url)))
  const buildInfoModule = modulePath('src/buildInfo.ts')
  const docsRootsModule = modulePath('src/docsRoots.ts')
  const build = `${version}+${gitCommit()}.ts`
  const buildInfo = `export const VERSION = ${JSON.stringify(version)}\nexport const BUILD = ${JSON.stringify(build)}\n`
  const docsRoots = [
    "import { join } from 'node:path'",
    "import { fileURLToPath } from 'node:url'",
    '',
    "const here = fileURLToPath(new URL('.', import.meta.url))",
    'export const DOC_ROOTS: readonly string[] = [join(here, "references")]',
    '',
  ].join('\n')
  return {
    name: 'unityuse:stamp-build-modules',
    transform(_code, id) {
      const normalized = normalize(id)
      if (normalized === buildInfoModule) return { code: buildInfo }
      if (normalized === docsRootsModule) return { code: docsRoots }
      return null
    },
  }
}

/** Commit being built; "unknown" outside a git checkout (a source export). */
function gitCommit(): string {
  try {
    return execFileSync('git', ['rev-parse', 'HEAD'], { encoding: 'utf-8', stdio: ['ignore', 'pipe', 'ignore'] }).trim()
  } catch {
    return 'unknown'
  }
}
