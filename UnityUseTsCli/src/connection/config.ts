/** `.unityuse/connection` in the working directory (UnityUseCore's `ConfigManager`):
 * which Unity instance the commands of this directory talk to.
 *
 * The file follows the process working directory, so a shell that drifts with
 * `cd` silently writes it somewhere else — which is why creating the directory
 * is announced with the full path, for the agent to verify.
 */

import { existsSync, mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { tryParseInt32 } from '../args.ts'
import type { RunContext } from '../context.ts'

export const CONFIG_DIR = '.unityuse'
export const CONFIG_FILE = 'connection'

export interface ConnectionConfig {
  /** Pipe name (NamedPipe) or host:port string (TCP). */
  name: string
  /** TCP host; non-empty only for a TCP connection. */
  host: string | null
  /** TCP port; set only for a TCP connection. */
  port: number | null
  /** Pairing token for a token-protected Player. Plain text lives only in this
   * file; only a one-time proof ever goes on the wire. */
  token: string | null
  /** Unity project root — the anchor for pipe-name self-healing and addressing by path. */
  projectPath: string | null
}

export function isTcp(config: ConnectionConfig): boolean {
  return config.host !== null && config.host !== '' && config.port !== null
}

export function connectionPath(ctx: RunContext): string {
  return join(ctx.cwd, CONFIG_DIR, CONFIG_FILE)
}

/** The legacy forms: a bare pipe name, or host:port. */
export function parseConnectionConfig(raw: string): ConnectionConfig {
  if (raw === '') return { name: '', host: null, port: null, token: null, projectPath: null }
  if (raw.includes(':')) {
    const parts = raw.split(':')
    const port = parts.length === 2 ? tryParseInt32(parts[1]!) : undefined
    if (port !== undefined) return { name: raw, host: parts[0]!, port, token: null, projectPath: null }
  }
  return { name: raw, host: null, port: null, token: null, projectPath: null }
}

/** Read the saved connection. `problem` is set when the file exists but cannot
 * be used (empty, broken JSON, wrong field types): the caller then falls back
 * to auto-pairing AND says why — a saved connection is never bypassed silently. */
export function tryLoadConnection(ctx: RunContext): { config: ConnectionConfig | null; problem: string | null } {
  const path = connectionPath(ctx)
  if (!existsSync(path)) return { config: null, problem: null }

  const content = readFileSync(path, 'utf-8').trim()
  if (content === '') {
    return { config: null, problem: `${CONFIG_DIR}/${CONFIG_FILE} is empty (${path})` }
  }

  if (content.startsWith('{')) {
    try {
      return { config: readConfigJson(content), problem: null }
    } catch (error) {
      // Broken JSON (a half-written file, a hand-made bad escape): fall back to
      // discovery — but disclose it. Treating the text as a pipe name would
      // produce connection attempts against a pipe called {"name":...}.
      return {
        config: null,
        problem: `${CONFIG_DIR}/${CONFIG_FILE} is not valid JSON (${path}): ${error instanceof Error ? error.message : String(error)} — re-pair to rewrite it`,
      }
    }
  }

  return { config: parseConnectionConfig(content), problem: null }
}

/** Write the saved connection. Returns the "directory created" note when this
 * call created `.unityuse/`, null when it already existed. */
export function saveConnection(ctx: RunContext, config: ConnectionConfig): string | null {
  const path = connectionPath(ctx)
  const dir = join(ctx.cwd, CONFIG_DIR)
  let dirCreatedNote: string | null = null
  if (!existsSync(dir)) {
    mkdirSync(dir)
    dirCreatedNote =
      `[unityuse] connection dir created: ${resolve(dir)} ` +
      '(it follows the process CWD — verify this is your intended working root) ' +
      `| keep it out of version control: add '${CONFIG_DIR}/' to .gitignore`
  }

  const json = JSON.stringify({
    name: config.name,
    host: config.host,
    port: config.port,
    is_tcp: isTcp(config),
    token: config.token,
    project_path: config.projectPath,
  })
  // Atomic: an MCP server and CLI processes share this file; a plain write
  // under concurrency leaves a half-written file behind.
  const tempPath = `${path}.tmp`
  writeFileSync(tempPath, json)
  renameSync(tempPath, path)
  return dirCreatedNote
}

export function clearConnection(ctx: RunContext): void {
  const path = connectionPath(ctx)
  if (existsSync(path)) rmSync(path)
}

/** The JSON form, field by field with the types the C# reader enforces. */
function readConfigJson(content: string): ConnectionConfig {
  let value: unknown
  try {
    value = JSON.parse(content)
  } catch (error) {
    throw new Error(error instanceof Error ? error.message : String(error))
  }
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    throw new Error('the saved connection must be a JSON object')
  }
  const record = value as Record<string, unknown>
  return {
    name: readString(record['name'], 'name') ?? '',
    host: readString(record['host'], 'host'),
    port: readPort(record['port']),
    token: readString(record['token'], 'token'),
    projectPath: readString(record['project_path'], 'project_path'),
  }
}

/** A string field: absent or null means "not set". */
function readString(value: unknown, field: string): string | null {
  if (value === undefined || value === null) return null
  if (typeof value === 'string') return value
  throw new Error(`field "${field}" must be a string`)
}

function readPort(value: unknown): number | null {
  if (value === undefined || value === null) return null
  if (typeof value === 'number' && Number.isInteger(value) && value >= -2147483648 && value <= 2147483647) return value
  throw new Error('field "port" must be an integer')
}
