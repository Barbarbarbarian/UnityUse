/** Connection-target resolution, mirroring the CLI's `.unityuse/connection` behavior.
 *
 * Discovery order (matches UnityUseCli):
 *   1. explicit options (tests, panel pickers)
 *   2. `.unityuse/connection` in the working directory
 *   3. fall back to the Editor named pipe for a known project name
 *
 * Named pipes: Windows `\\.\pipe\<name>`, Unix socket at
 * `GetTempPath()/CoreFxPipe_<name>` (resolved by the Node transport —
 * see `src/node/transport.ts`; the logical name is used everywhere else).
 * TCP targets are remote/Player connections (port 62211; UDP beacon discovery
 * is out of scope for the first version).
 *
 * Runtime-agnostic: no Node, no DSH imports.
 */

export type ConnectionTarget =
  | { kind: 'pipe'; /** Full pipe name, e.g. `unity_use_myproject`. */ name: string }
  | { kind: 'tcp'; host: string; port: number }

/** Shape of the `.unityuse/connection` file (snake_case keys, verified against a live file). */
export interface ConnectionFile {
  name: string | null
  host: string | null
  port: number | null
  is_tcp: boolean
  /** Pairing token for token-protected Players (TCP only); null when unset. */
  token: string | null
  /** Project root the saved pipe belonged to — what the C# CLI re-pairs by when
   * a package upgrade renames the pipe (see `PairingPolicy.ReresolveConfig`). */
  project_path: string | null
}

export function parseConnectionFile(json: string): ConnectionFile | undefined {
  let value: unknown
  try {
    value = JSON.parse(json)
  } catch {
    return undefined
  }
  if (typeof value !== 'object' || value === null) return undefined
  const record = value as Record<string, unknown>
  const name = record['name']
  const isTcp = record['is_tcp']
  return {
    name: typeof name === 'string' ? name : null,
    host: typeof record['host'] === 'string' ? record['host'] : null,
    port: typeof record['port'] === 'number' ? record['port'] : null,
    is_tcp: isTcp === true,
    token: typeof record['token'] === 'string' ? record['token'] : null,
    project_path: typeof record['project_path'] === 'string' ? record['project_path'] : null,
  }
}

export function toTarget(file: ConnectionFile): ConnectionTarget | undefined {
  if (file.is_tcp) {
    if (file.host === null || file.port === null) return undefined
    return { kind: 'tcp', host: file.host, port: file.port }
  }
  if (file.name === null) return undefined
  return { kind: 'pipe', name: file.name }
}

/** Strip the `_<8-hex>` path-hash suffix from a pipe name (2026-10-27 hashed
 * naming `unity_use_<basename>_<hash>`, mirroring UnityUseCore's PipeName).
 * A name that merely ends in 8 hex chars and would reduce to the bare
 * `unity_use` prefix (e.g. `unity_use_deadbeef`) is left intact. */
export function stripHashSuffix(pipeName: string): string {
  const match = /(.+)_([0-9a-f]{8})$/.exec(pipeName)
  const base = match?.[1]
  return base !== undefined && base !== 'unity_use' ? base : pipeName
}

/** Sanitize a project name the way the pipe producers do (Unicode letters,
 * digits and `_` kept, everything else → `_`, lowercased). Keep in sync with
 * UnityUseCore's PipeName.Sanitize / the Unity package's SanitizeName. */
export function sanitizeProjectName(name: string): string {
  let out = ''
  for (const c of name) out += /\p{L}|\p{N}|_/u.test(c) ? c : '_'
  return out.toLowerCase()
}

/** Resolve a bare project name to the single live pipe whose hash-stripped
 * base name matches. Throws (plain Error; callers wrap) on zero or multiple
 * matches — constructing `unity_use_<name>` stopped being reliable when pipe
 * names gained the path-hash suffix. */
export function resolveProjectPipe(projectName: string, pipes: readonly { name: string }[]): ConnectionTarget {
  const base = sanitizeProjectName(projectName)
  const matches = pipes.filter((p) => stripHashSuffix(p.name).slice('unity_use_'.length) === base)
  if (matches.length === 1) return { kind: 'pipe', name: matches[0]!.name }
  const listing = pipes.map((p) => p.name).join(', ') || '(none)'
  if (matches.length === 0) {
    throw new Error(`no live Unity pipe matches project '${projectName}' — live pipes: ${listing}; pass the full pipe name or check the editor is running`)
  }
  throw new Error(`project '${projectName}' matches ${matches.length} live pipes: ${matches.map((m) => m.name).join(', ')} — pass the full pipe name`)
}

/** True when the target is the local machine (Editor path display differs for remote). */
export function isRemote(target: ConnectionTarget): boolean {
  return target.kind === 'tcp' && target.host !== 'localhost' && target.host !== '127.0.0.1'
}
