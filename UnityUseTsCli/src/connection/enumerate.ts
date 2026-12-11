/** Local instance enumeration (UnityUseCore's `NamedPipeEnumerator`).
 *
 * Pure filesystem, no network, no waiting: Windows lists the `\\.\pipe\` device
 * directory, Unix looks where .NET lays named-pipe sockets down — `GetTempPath()`
 * with a `CoreFxPipe_` prefix, plus `/tmp` so a TMPDIR difference between the
 * Editor and this CLI still matches. */

import { readdirSync } from 'node:fs'
import { tmpdir } from 'node:os'
import type { RunContext } from '../context.ts'
import { logError } from '../logger.ts'
import { baseNameOf, PIPE_PREFIX } from './pipeName.ts'
import type { PipeInfo } from './types.ts'

const WINDOWS_PIPE_DIR = '\\\\.\\pipe\\'
const COREFX_PREFIX = 'CoreFxPipe_'

/** Every local UnityUse pipe, in the order the OS enumerates them (the order
 * `scan` prints them in). `query` keeps names containing it, case-insensitively. */
export function listLocalPipes(ctx: RunContext, query: string | null): PipeInfo[] {
  return process.platform === 'win32' ? listWindowsPipes(ctx, query) : listUnixPipes(ctx, query)
}

function listWindowsPipes(ctx: RunContext, query: string | null): PipeInfo[] {
  const pipes: PipeInfo[] = []
  try {
    const needle = query?.toLowerCase()
    for (const entry of readdirSync(WINDOWS_PIPE_DIR)) {
      if (!entry.startsWith(PIPE_PREFIX)) continue
      const pipeName = entry
      if (needle !== undefined && !pipeName.toLowerCase().includes(needle)) continue
      pipes.push(newPipe(pipeName))
    }
  } catch (error) {
    logError(ctx, 'Failed to enumerate Windows pipes', error)
  }
  return pipes
}

function listUnixPipes(ctx: RunContext, query: string | null): PipeInfo[] {
  const pipes: PipeInfo[] = []

  const searchDirs: string[] = []
  for (const dir of [tmpdir(), '/tmp']) {
    const full = dir.replace(/[/\\]+$/, '')
    if (!searchDirs.includes(full)) searchDirs.push(full)
  }

  const needle = query?.toLowerCase()
  try {
    for (const dir of searchDirs) {
      for (const entry of readdirSync(dir)) {
        const isCoreFx = entry.startsWith(`${COREFX_PREFIX}${PIPE_PREFIX}`)
        if (!isCoreFx && !entry.startsWith(PIPE_PREFIX)) continue
        // Clients use the raw name; .NET adds CoreFxPipe_ internally
        const pipeName = entry.startsWith(COREFX_PREFIX) ? entry.slice(COREFX_PREFIX.length) : entry
        if (needle !== undefined && !pipeName.toLowerCase().includes(needle) && !entry.toLowerCase().includes(needle)) continue
        pipes.push(newPipe(pipeName))
      }
    }
    // One pipe can match both patterns
    return pipes.filter((pipe, index) => pipes.findIndex((other) => other.name === pipe.name) === index)
  } catch (error) {
    ctx.err(`[UnityUseCore] Failed to enumerate Unix pipes: ${error instanceof Error ? error.message : String(error)}`)
  }
  return pipes
}

function newPipe(pipeName: string): PipeInfo {
  return {
    name: pipeName,
    projectName: baseNameOf(pipeName),
    host: null,
    port: null,
    version: 1,
    projectPath: null,
    unityVersion: null,
    isEditor: null,
    responding: null,
  }
}
