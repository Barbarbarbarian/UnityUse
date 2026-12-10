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
    plugins: [stampBuildInfo(packageVersion)],
  },
])

/** Replaces src/buildInfo.ts with the real identity while bundling: `version` then
 * reports the package version and the commit the bundle was built from (the `.ts`
 * suffix tells the two engines apart in a bug report). */
function stampBuildInfo(version: string): Plugin {
  const buildInfoModule = normalize(fileURLToPath(new URL('src/buildInfo.ts', import.meta.url)))
  const build = `${version}+${gitCommit()}.ts`
  const source = `export const VERSION = ${JSON.stringify(version)}\nexport const BUILD = ${JSON.stringify(build)}\n`
  return {
    name: 'unityuse:stamp-build-info',
    transform(_code, id) {
      if (normalize(id) !== buildInfoModule) return null
      return { code: source }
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
