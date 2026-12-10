/** Shared pieces of the golden harness (see golden-cases.ts for the idea). */

import { spawnSync } from 'node:child_process'
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join } from 'node:path'
import type { GoldenCase } from './golden-cases.ts'

export const GOLDEN_DIR = join(import.meta.dirname, 'golden')

/** What the recorder saves per case. */
export interface GoldenRecord extends GoldenCase {
  readonly id: string
  readonly argv: readonly string[]
  readonly env: Readonly<Record<string, string>>
  readonly exitCode: number | null
  /** stdout, normalized */
  readonly stdout: string
  /** stderr, normalized */
  readonly stderr: string
}

const SCRUBBED = ['UNITYUSE_JSON', 'UNITYUSE_LOG_FILE', 'UNITYUSE_DEBUG'] as const

/** The process environment without this CLI's switches, plus the case's own. */
export function cleanEnv(extra: Readonly<Record<string, string>> = {}): NodeJS.ProcessEnv {
  const env: NodeJS.ProcessEnv = { ...process.env }
  for (const name of SCRUBBED) delete env[name]
  return { ...env, ...extra }
}

/** A fresh directory with the case's files in place. */
export function makeRunDir(files: Readonly<Record<string, string>> | undefined): string {
  const dir = mkdtempSync(join(tmpdir(), 'unityuse-golden-'))
  for (const [path, content] of Object.entries(files ?? {})) {
    const target = join(dir, path)
    mkdirSync(dirname(target), { recursive: true })
    writeFileSync(target, content)
  }
  return dir
}

export function removeRunDir(dir: string): void {
  rmSync(dir, { recursive: true, force: true })
}

/** Text that must read the same on every machine, in every build:
 *  - LF line endings (the C# engine writes CRLF on Windows)
 *  - the run directory as `<CWD>`
 *  - the version and the build identity as `<VERSION>` / `<BUILD>` */
export function normalizeGolden(text: string, cwd: string): string {
  return text
    .replace(/\r\n/g, '\n')
    .split(cwd)
    .join('<CWD>')
    .replace(/UnityUse (\S+) \(build (\S+)\)/g, 'UnityUse <VERSION> (build <BUILD>)')
    .replace(/"cli_version": "([^"]*)"/g, '"cli_version": "<VERSION>"')
    .replace(/"build": "([^"]*)"/g, '"build": "<BUILD>"')
}

/** Run one case through an external engine and normalize its output.
 * `command` is the engine — the C# exe for the recorder, `node dist/UnityUse.mjs` for the bundle smoke. */
export function recordWith(command: readonly string[], goldenCase: GoldenCase, cwd: string): GoldenRecord {
  const result = spawnSync(command[0]!, [...command.slice(1), ...goldenCase.argv], {
    cwd,
    env: cleanEnv(goldenCase.env),
    windowsHide: true,
    timeout: 120_000,
  })
  if (result.error !== undefined) throw result.error
  const stdout = new TextDecoder().decode(result.stdout)
  const stderr = new TextDecoder().decode(result.stderr)
  return {
    id: goldenCase.id,
    argv: goldenCase.argv,
    env: goldenCase.env ?? {},
    exitCode: result.status,
    stdout: normalizeGolden(stdout, cwd),
    stderr: normalizeGolden(stderr, cwd),
  }
}

/** First place two texts diverge, for a readable assertion message. */
export function firstDivergence(expected: string, actual: string): string {
  const expectedLines = expected.split('\n')
  const actualLines = actual.split('\n')
  const limit = Math.max(expectedLines.length, actualLines.length)
  for (let i = 0; i < limit; i++) {
    if (expectedLines[i] !== actualLines[i]) {
      const at = `line ${i + 1}`
      if (expectedLines[i] === undefined) return `${at}: unexpected extra line ${JSON.stringify(actualLines[i])}`
      if (actualLines[i] === undefined) return `${at}: missing line ${JSON.stringify(expectedLines[i])}`
      return `${at}:\n  expected: ${JSON.stringify(expectedLines[i])}\n  actual:   ${JSON.stringify(actualLines[i])}`
    }
  }
  return '(no divergence found)'
}
