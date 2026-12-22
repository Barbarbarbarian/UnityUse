/** Which instance a `pair` argument (or no argument) means — UnityUseCore's
 * `PairingPolicy`, a pure function over the probed instance list.
 *
 * Shared by `pair`, by the per-command auto-connect and by the MCP server, so
 * all three always agree on what a target means:
 *
 *   host:port          remote Player, tried first (a Windows drive letter stops it)
 *   full pipe name     also with a `\\.\pipe\` prefix; and a pre-hash bare name
 *   project path       exact, then a segment-aligned suffix ('Dev/MyGame', 'MyGame'),
 *                      then substring — the last only for arguments that look like paths
 *   project name       bare-name fallback: pipe base name or project folder name
 *
 * With no argument: the only instance; or, with several, the one whose project
 * root contains the working directory; anything else is ambiguous — never a guess.
 */

import { basename, isAbsolute, resolve } from 'node:path'
import type { ConnectionConfig } from './config.ts'
import { isTcp } from './config.ts'
import { baseNameOf, expandUserPath, normalizePath, pathContains, samePath, sanitize, stripHashSuffix } from './pipeName.ts'
import { isRemote } from './types.ts'
import type { PipeInfo } from './types.ts'

export type PairTargetKind =
  | 'none'
  | 'single'
  | 'cwd-unique'
  | 'exact-pipe'
  | 'tcp-explicit'
  | 'by-path'
  | 'by-name'
  | 'ambiguous'
  | 'not-found'

export interface PairTarget {
  readonly kind: PairTargetKind
  /** The chosen instance; null for none / ambiguous / not-found / tcp-explicit. */
  readonly pipe: PipeInfo | null
  /** Every instance that took part in the decision — the raw material of an error listing. */
  readonly candidates: readonly PipeInfo[]
  readonly tcpHost: string | null
  readonly tcpPort: number | null
}

export function resolvePairTarget(cwd: string, arg: string | null, probed: readonly PipeInfo[]): PairTarget {
  if (probed.length === 0) return { kind: 'none', pipe: null, candidates: [], tcpHost: null, tcpPort: null }
  if (arg !== null) return resolveExplicit(cwd, arg, probed)
  if (probed.length === 1) return { kind: 'single', pipe: probed[0]!, candidates: [...probed], tcpHost: null, tcpPort: null }

  const hits = probed.filter((p) => p.projectPath !== null && pathContains(cwd, p.projectPath, cwd))
  if (hits.length === 1) return { kind: 'cwd-unique', pipe: hits[0]!, candidates: [...probed], tcpHost: null, tcpPort: null }

  return { kind: 'ambiguous', pipe: null, candidates: [...probed], tcpHost: null, tcpPort: null }
}

function resolveExplicit(cwd: string, arg: string, probed: readonly PipeInfo[]): PairTarget {
  const candidates = [...probed]
  // host:port syntax first — a Windows drive path is stopped by the port parse
  const hostPort = splitHostPort(arg)
  if (hostPort !== null) return { kind: 'tcp-explicit', pipe: null, candidates, tcpHost: hostPort[0], tcpPort: hostPort[1] }

  const exact = probed.filter((p) => p.name === arg || `\\\\.\\pipe\\${p.name}` === arg)
  if (exact.length === 1) return { kind: 'exact-pipe', pipe: exact[0]!, candidates, tcpHost: null, tcpPort: null }
  if (exact.length > 1) return { kind: 'ambiguous', pipe: null, candidates, tcpHost: null, tcpPort: null }

  // A bare name from before the hash suffix ("unity_use_mygame" — once the real
  // pipe name) matches by hash-stripped equality. Only a unique hit; two projects
  // sanitized to the same base are an ambiguity, not a choice.
  const legacyBare = probed.filter((p) => stripHashSuffix(p.name) === arg)
  if (legacyBare.length === 1) return { kind: 'exact-pipe', pipe: legacyBare[0]!, candidates, tcpHost: null, tcpPort: null }
  if (legacyBare.length > 1) return { kind: 'ambiguous', pipe: null, candidates, tcpHost: null, tcpPort: null }

  const byPath = matchByPath(cwd, arg, probed)
  if (byPath !== null) return byPath
  const byName = matchByName(arg, probed)
  if (byName !== null) return byName

  return { kind: 'not-found', pipe: null, candidates, tcpHost: null, tcpPort: null }
}

/** Exact = 3 > segment-aligned suffix = 2 > substring = 1 (only for arguments
 * that look like paths). The strongest tier wins, and only when it is unique.
 * A relative argument is not anchored to the working directory — it means "a
 * path that ends like this". A POSIX drive-letter spelling (`/c/...` — Git Bash,
 * `/mnt/c/...` — WSL) is a second reading of the same argument, alongside the
 * first: entrances without an MSYS conversion layer (the MCP/DSH JSON parameter
 * channel) produce these, where the only reading resolved against the current
 * drive and missed tier by tier. Only a hit on a live pipe pairs — no new
 * guessing. */
function pathTier(projectPath: string, target: string, allowSubstring: boolean): number {
  return projectPath === target ? 3
    : projectPath.endsWith(`/${target}`) ? 2
      : allowSubstring && projectPath.includes(target) ? 1
        : 0
}

function matchByPath(cwd: string, arg: string, probed: readonly PipeInfo[]): PairTarget | null {
  const expanded = expandUserPath(arg)
  // Substring is for arguments with a separator or a root only: a bare name goes
  // to the name fallback, or "MyGame" would hit /x/MyGame2.
  const allowSubstring = arg.includes('/') || arg.includes('\\') || isAbsolute(arg)
  const target = normalizePath(isAbsolute(expanded) ? resolve(cwd, expanded) : expanded)
  const posix = posixDrivePath(expanded)
  const posixTarget = posix === null ? null : normalizePath(resolve(cwd, posix))

  let bestTier = 0
  let hits: PipeInfo[] = []
  for (const pipe of probed) {
    if (pipe.projectPath === null) continue
    const projectPath = normalizePath(resolve(cwd, pipe.projectPath))
    let tier = pathTier(projectPath, target, allowSubstring)
    if (posixTarget !== null) tier = Math.max(tier, pathTier(projectPath, posixTarget, allowSubstring))
    if (tier === 0) continue
    if (tier > bestTier) {
      bestTier = tier
      hits = [pipe]
    } else if (tier === bestTier) {
      hits.push(pipe)
    }
  }

  const candidates = [...probed]
  if (hits.length === 1) return { kind: 'by-path', pipe: hits[0]!, candidates, tcpHost: null, tcpPort: null }
  if (hits.length === 0) return null
  return { kind: 'ambiguous', pipe: null, candidates, tcpHost: null, tcpPort: null }
}

/** The POSIX drive-letter readings of a path, as a Windows path: `/c/Users/...`
 * (Git Bash / MSYS) and `/mnt/c/Users/...` (WSL mounts) read as `C:\Users\...`.
 * Single-letter drive forms only — `/usr/local` and `/mnt/usb` are not drives.
 * A pure string mapping: whether the drive exists is decided by the tier match. */
export function posixDrivePath(path: string): string | null {
  if (path === '' || !path.startsWith('/')) return null

  // /mnt/<drive>/... (the WSL mount style)
  if (
    path.length > 6
    && path.startsWith('/mnt/')
    && isAsciiLetter(path[5]!)
    && path[6] === '/'
  ) {
    return `${path[5]!.toUpperCase()}:\\${path.slice(7)}`
  }

  // /<drive>/... (the Git Bash / MSYS style)
  if (path.length > 2 && isAsciiLetter(path[1]!) && path[2] === '/') {
    return `${path[1]!.toUpperCase()}:\\${path.slice(3)}`
  }
  return null
}

function isAsciiLetter(character: string): boolean {
  return (character >= 'a' && character <= 'z') || (character >= 'A' && character <= 'Z')
}

/** By name: hash-stripped pipe base name == sanitize(arg), or the project's
 * folder name == arg (case-insensitive). Only a unique hit. */
function matchByName(arg: string, probed: readonly PipeInfo[]): PairTarget | null {
  const sanitized = sanitize(arg)
  const hits = probed.filter(
    (pipe) =>
      baseNameOf(pipe.name).toLowerCase() === sanitized
      || (pipe.projectPath !== null && sanitize(basename(pipe.projectPath.replace(/[/\\]+$/, ''))) === sanitized),
  )
  const candidates = [...probed]
  if (hits.length === 1) return { kind: 'by-name', pipe: hits[0]!, candidates, tcpHost: null, tcpPort: null }
  if (hits.length === 0) return null
  return { kind: 'ambiguous', pipe: null, candidates, tcpHost: null, tcpPort: null }
}

/** `host:port` (IPv6 literals are out of scope, as they always were): the host
 * and the port 1–65535, or null when `arg` is not that shape. */
export function splitHostPort(arg: string): [string, number] | null {
  const parts = arg.split(':')
  if (parts.length !== 2) return null
  const host = parts[0]!
  const portText = parts[1]!
  if (host.trim() === '') return null
  if (!/^\s*[+-]?[0-9]+\s*$/.test(portText)) return null
  const port = Number(portText.trim())
  if (port < 1 || port > 65535) return null
  return [host, port]
}

/** Pipe-name self-healing: the saved pipe name is gone from the list — try to
 * move the saved connection to the same project's current name. The stored
 * project path decides (most trustworthy); a config without one falls back to
 * the hash-stripped base name. Only a unique hit is adopted; a name that is
 * still live, a TCP config, zero or several hits all return null — an error
 * listing beats a guess. */
export function reresolveConfig(config: ConnectionConfig, probed: readonly PipeInfo[], cwd: string): ConnectionConfig | null {
  if (isTcp(config) || config.name === '') return null
  if (probed.some((p) => p.name === config.name)) return null // still live, nothing to heal

  if (config.projectPath !== null && config.projectPath !== '') {
    // An explicit path that does not match: the project is most likely closed or
    // moved — report that rather than guess by name.
    const byPath = probed.filter((p) => p.projectPath !== null && samePath(cwd, p.projectPath, config.projectPath!))
    return byPath.length === 1 ? adopted(config, byPath[0]!) : null
  }

  const wanted = sanitize(baseNameOf(config.name))
  const byName = probed.filter((p) => baseNameOf(p.name).toLowerCase() === wanted)
  return byName.length === 1 ? adopted(config, byName[0]!) : null
}

function adopted(config: ConnectionConfig, pipe: PipeInfo): ConnectionConfig {
  return {
    name: pipe.name,
    host: pipe.host,
    port: pipe.port,
    token: config.token,
    projectPath: pipe.projectPath ?? config.projectPath,
  }
}

/** The instance listing every "pick one" error uses: base name, project path,
 * remote endpoint, liveness. */
export function formatCandidates(instances: readonly PipeInfo[]): string {
  return instances
    .map(
      (p, i) =>
        `  ${i + 1}. ${p.projectName}`
        + (p.projectPath !== null ? `  ${p.projectPath}` : '')
        + (isRemote(p) ? `  (${p.host}:${p.port})` : '')
        + (p.responding === false ? '  [not responding]' : ''),
    )
    .join('\n')
}
