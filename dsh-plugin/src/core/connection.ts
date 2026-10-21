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

/** Default Editor pipe name for a Unity project name (no `.unityuse/` file needed). */
export function editorPipeForProject(projectName: string): ConnectionTarget {
  return { kind: 'pipe', name: `unity_use_${projectName}` }
}

/** True when the target is the local machine (Editor path display differs for remote). */
export function isRemote(target: ConnectionTarget): boolean {
  return target.kind === 'tcp' && target.host !== 'localhost' && target.host !== '127.0.0.1'
}
