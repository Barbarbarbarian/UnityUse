/** Shared test plumbing: a working directory with captured streams, as the
 * engine's `run()` sees a process. */

import { mkdtempSync, rmSync } from 'node:fs'
import { createServer } from 'node:net'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import type { RunContext } from '../src/context.ts'

const SCRUBBED = ['UNITYUSE_JSON', 'UNITYUSE_LOG_FILE', 'UNITYUSE_DEBUG'] as const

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

export async function makeHarness(options: { json?: boolean; env?: Readonly<Record<string, string>> } = {}): Promise<Harness> {
  const dir = mkdtempSync(join(tmpdir(), 'unityuse-test-'))
  const env: NodeJS.ProcessEnv = { ...process.env }
  for (const name of SCRUBBED) delete env[name]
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
    exitCode: 0,
    out: (line) => {
      stdout += `${line}\n`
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
