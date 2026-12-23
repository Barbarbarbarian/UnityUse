/** Shared test plumbing: a working directory with captured streams, as the
 * engine's `run()` sees a process. */

import { mkdtempSync, rmSync } from 'node:fs'
import { createServer } from 'node:net'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { CLOSED_STDIN } from '../src/context.ts'
import type { RunContext, StdinSource } from '../src/context.ts'

const SCRUBBED = ['UNITYUSE_JSON', 'UNITYUSE_LOG_FILE', 'UNITYUSE_DEBUG', 'UNITYUSE_TEST_UNITY_RUNNING'] as const

/** Bind a port to learn a free one, then release it: a "connection refused" target. */
export async function reserveReleasedPort(): Promise<number> {
  const server = createServer()
  await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve))
  const { port } = server.address() as { port: number }
  await new Promise<void>((resolve) => server.close(() => resolve()))
  return port
}

/** A string as a regular expression that matches exactly that string. */
export function escapeRegExp(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

export interface Harness {
  readonly ctx: RunContext
  /** A fresh temp directory, the context's working directory. */
  readonly dir: string
  readonly stdout: () => string
  readonly stderr: () => string
  /** Stderr so far, one entry per line. */
  readonly stderrLines: () => string[]
  /** The client-side log file, as written so far. */
  readonly fileLog: () => string
  close(): void
}

export interface HarnessOptions {
  readonly json?: boolean
  readonly env?: Readonly<Record<string, string>>
  /** What execute_stdin finds on stdin, as a pipe would deliver it. Absent: nothing was piped. */
  readonly stdin?: string
  /** stdin is an interactive terminal: execute_stdin must refuse to wait for it. */
  readonly interactiveStdin?: boolean
}

export async function makeHarness(options: HarnessOptions = {}): Promise<Harness> {
  const dir = mkdtempSync(join(tmpdir(), 'unityuse-test-'))
  const env: NodeJS.ProcessEnv = { ...process.env }
  for (const name of SCRUBBED) delete env[name]
  // NU-190: pin the Unity-process probe off unless a test opts in, so the
  // no-instances triage texts are machine-independent here too
  env['UNITYUSE_TEST_UNITY_RUNNING'] = '0'
  Object.assign(env, options.env)
  let stdout = ''
  let stderr = ''
  let file = ''
  const ctx: RunContext = {
    jsonMode: options.json === true,
    cwd: dir,
    env,
    log: {
      fileLog: (line) => {
        file += `${line}\n`
      },
      trace: (line) => {
        file += `${line}\n`
      },
    },
    stdin: stdinOf(options),
    exitCode: 0,
    out: (line) => {
      stdout += `${line}\n`
    },
    write: (text) => {
      stdout += text
    },
    err: (line) => {
      stderr += `${line}\n`
    },
  }
  return {
    ctx,
    dir,
    stdout: () => stdout,
    stderr: () => stderr,
    stderrLines: () => stderr.split('\n').filter((line) => line !== ''),
    fileLog: () => file,
    close: () => rmSync(dir, { recursive: true, force: true }),
  }
}

function stdinOf(options: HarnessOptions): StdinSource {
  if (options.interactiveStdin === true) return { redirected: false, readAll: () => new Promise(() => {}) }
  if (options.stdin === undefined) return CLOSED_STDIN
  const text = options.stdin
  return { redirected: true, readAll: async () => text }
}
