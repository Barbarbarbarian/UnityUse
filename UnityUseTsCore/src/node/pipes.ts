/** Live UnityUse pipe enumeration — no connection, local names only.
 *
 * Mirrors UnityUseCore's `NamedPipeEnumerator`: Windows lists `\\.\pipe\`;
 * Unix scans `GetTempPath()` (os.tmpdir()) with a `/tmp` fallback — .NET lays
 * the sockets at `$TMPDIR/CoreFxPipe_<name>`, `/tmp` only on Linux — plus the
 * raw-name variant, stripped to the logical name.
 *
 * Lives in `src/node/` (not `core/`) because it touches the filesystem —
 * the boundary test keeps `core/` runtime-free.
 */

import { readdirSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { stripHashSuffix } from '../core/connection.ts'

/** Every UnityUse pipe name starts with this (`unity_use_<project>_<8-hex>`). */
export const PIPE_PREFIX = 'unity_use_'

const UNIX_SOCKET_PREFIX = 'CoreFxPipe_'

export interface PipeInfo {
  /** Full pipe name, e.g. `unity_use_myproject_a1b2c3d4`. */
  name: string
  /** Hash-stripped base name after the prefix, e.g. `myproject`. */
  project_name: string
}

/** Logical names of every live UnityUse pipe (one per running Editor or
 * Player host), sorted. Empty when nothing is running. */
export function listPipeNames(): string[] {
  const names = new Set<string>()
  const dirs = process.platform === 'win32'
    ? ['\\\\.\\pipe\\']
    : [...new Set([tmpdir().replace(/\/$/, ''), '/tmp'])]
  for (const dir of dirs) {
    let entries: string[]
    try {
      entries = readdirSync(dir)
    } catch {
      continue
    }
    for (const entry of entries) {
      if (entry.startsWith(PIPE_PREFIX)) {
        names.add(entry)
      } else if (process.platform !== 'win32' && entry.startsWith(`${UNIX_SOCKET_PREFIX}${PIPE_PREFIX}`)) {
        names.add(entry.slice(UNIX_SOCKET_PREFIX.length))
      }
    }
  }
  return [...names].sort()
}

/** {@link listPipeNames} as records, narrowed by a case-insensitive substring
 * of the pipe name when `query` is given. */
export function scanPipes(query?: string): { pipes: PipeInfo[] } {
  const needle = query?.toLowerCase()
  const pipes = listPipeNames()
    .filter((name) => needle === undefined || name.toLowerCase().includes(needle))
    .map((name) => ({ name, project_name: stripHashSuffix(name).slice(PIPE_PREFIX.length) }))
  return { pipes }
}
