/** Boundary guard for the shared TypeScript library and its consumers.
 *
 * UnityUseTsCore has no package manifest on purpose — consumers import its
 * sources by relative path. Nothing enforces the direction of that dependency
 * except this test:
 *
 *   core/        may import only core/  — no Node builtins, no npm packages,
 *                no other layer (it must stay runtime-agnostic)
 *   node/        may import node/ and core/, plus `node:` builtins — never npm
 *   consumers    (dsh-plugin, UnityUseTsCli) may import their own src/ and the
 *                library's src/ — never each other, never the library's tests
 *
 * `@deepseek-ai/*` is allowed in exactly one place: the DSH plugin.
 *
 * Import specifiers are resolved to real paths before judging them, so a rule
 * cannot be dodged by writing the same dependency a different way (`../node`,
 * `../../x/node`, …).
 */

import assert from 'node:assert/strict'
import { existsSync, readdirSync, readFileSync } from 'node:fs'
import { dirname, isAbsolute, join, relative, resolve, sep } from 'node:path'
import { test } from 'node:test'

const LIB_ROOT = join(import.meta.dirname, '..')
const REPO_ROOT = join(LIB_ROOT, '..')
const CORE_SRC = join(LIB_ROOT, 'src', 'core')
const NODE_SRC = join(LIB_ROOT, 'src', 'node')

/** Consumer source roots, by name. A consumer that is not checked out is skipped. */
const CONSUMERS: ReadonlyArray<readonly [name: string, src: string]> = [
  ['dsh-plugin', join(REPO_ROOT, 'dsh-plugin', 'src')],
  ['UnityUseTsCli', join(REPO_ROOT, 'UnityUseTsCli', 'src')],
]

/** The files outside a consumer's own src/ and the library that it may import:
 * data it shares with the C# engine instead of copying it. */
const CONSUMER_EXTRA_FILES: Readonly<Record<string, readonly string[]>> = {
  // The frozen CLI surface — table.ts turns it into `help`.
  UnityUseTsCli: [join(REPO_ROOT, 'tools', 'cli-help-baseline.json')],
}

/** Static imports/exports, side-effect imports and dynamic `import(...)`. */
const SPECIFIER = /(?:\bfrom\s+|\bimport\s*\(\s*|\bimport\s+)(['"])([^'"\n]+)\1/g

interface ImportSite {
  specifier: string
  /** Absolute path for relative specifiers; undefined for bare ones (`node:fs`, `@scope/pkg`). */
  target: string | undefined
}

const toPosix = (path: string): string => path.split(sep).join('/')

function tsFiles(dir: string): string[] {
  return readdirSync(dir, { recursive: true })
    .map(String)
    .filter((name) => name.endsWith('.ts'))
    .map((name) => join(dir, name))
}

/** Drop comments so prose like "…import from '../x'…" in a doc comment is not read as code. */
function stripComments(source: string): string {
  return source.replace(/\/\*[\s\S]*?\*\//g, '').replace(/^\s*\/\/.*$/gm, '')
}

function importsOf(file: string): ImportSite[] {
  const source = stripComments(readFileSync(file, 'utf-8'))
  const sites: ImportSite[] = []
  for (const match of source.matchAll(SPECIFIER)) {
    const specifier = match[2]
    if (specifier === undefined) continue
    sites.push({
      specifier,
      target: specifier.startsWith('.') ? resolve(dirname(file), specifier) : undefined,
    })
  }
  return sites
}

function isInside(path: string, root: string): boolean {
  const rel = relative(root, path)
  return rel !== '' && !rel.startsWith('..') && !isAbsolute(rel)
}

function check(dir: string, judge: (site: ImportSite) => string | undefined): string[] {
  const violations: string[] = []
  for (const file of tsFiles(dir)) {
    for (const site of importsOf(file)) {
      const reason = judge(site)
      if (reason !== undefined) violations.push(`${toPosix(relative(REPO_ROOT, file))}: '${site.specifier}' ${reason}`)
    }
  }
  return violations
}

test('core/ imports stay inside core/ — runtime-agnostic, zero dependencies', () => {
  const violations = check(CORE_SRC, (site) => {
    if (site.target === undefined) return 'is a bare import; core/ may only import other core/ modules'
    if (!isInside(site.target, CORE_SRC)) return `resolves outside core/ (${toPosix(relative(LIB_ROOT, site.target))})`
    return undefined
  })
  assert.deepEqual(violations, [])
})

test('node/ imports stay inside the library and use nothing but node: builtins', () => {
  const violations = check(NODE_SRC, (site) => {
    if (site.target === undefined) {
      return site.specifier.startsWith('node:') ? undefined : 'is an npm/bare import; the library has no dependencies'
    }
    if (!isInside(site.target, CORE_SRC) && !isInside(site.target, NODE_SRC)) {
      return `resolves outside the library's src/ (${toPosix(relative(LIB_ROOT, site.target))})`
    }
    return undefined
  })
  assert.deepEqual(violations, [])
})

test('consumers import their own sources and the library — never each other, never the library tests', () => {
  const present = CONSUMERS.filter(([, src]) => existsSync(src))
  assert.ok(present.length > 0, 'no consumer is checked out — the guard would be vacuous')
  const violations: string[] = []
  for (const [name, src] of present) {
    const others = CONSUMERS.filter(([other]) => other !== name).map(([, otherSrc]) => otherSrc)
    violations.push(...check(src, (site) => {
      if (site.target === undefined) {
        if (site.specifier.startsWith('node:')) return undefined
        // The DSH framework is resolved by the host at runtime; it is the one bare import a consumer may have.
        if (name === 'dsh-plugin' && site.specifier.startsWith('@deepseek-ai/')) return undefined
        return `is an npm/bare import; ${name} runs on node: builtins and the shared library only`
      }
      // A local copy: the narrowing of `site.target` does not survive into the closures below.
      const target = site.target
      if (isInside(target, src)) return undefined
      if (isInside(target, join(LIB_ROOT, 'src'))) return undefined
      if (isInside(target, join(LIB_ROOT, 'tests'))) return 'reaches into the library tests'
      if ((CONSUMER_EXTRA_FILES[name] ?? []).includes(target)) return undefined
      if (others.some((other) => isInside(target, other))) return 'imports another consumer'
      return `resolves outside ${name}/src and the library (${toPosix(relative(REPO_ROOT, target))})`
    }))
  }
  assert.deepEqual(violations, [])
})

test('the DSH plugin talks to Unity through the shared transport, not its own', () => {
  const entry = join(REPO_ROOT, 'dsh-plugin', 'src', 'dsh', 'index.ts')
  if (!existsSync(entry)) return // that consumer is not checked out
  const sharedTransport = join(NODE_SRC, 'transport.ts')
  const usesShared = importsOf(entry).some((site) => site.target === sharedTransport)
  assert.ok(usesShared, 'dsh-plugin/src/dsh/index.ts must import UnityUseTsCore/src/node/transport.ts')
})
