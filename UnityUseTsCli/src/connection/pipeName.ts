/** Pipe naming and project-path comparison (UnityUseCore's `PipeName`).
 *
 * Pipes are `unity_use_<sanitized_basename>_<8hex>`, the hash being the first
 * four bytes of SHA-256 over the normalized full project path. Two editors on
 * same-named projects therefore never collide, and a saved pairing can follow
 * a project across a rename once its pipe name is known.
 */

import { createHash } from 'node:crypto'
import { realpathSync } from 'node:fs'
import { homedir } from 'node:os'
import { join, parse, resolve } from 'node:path'

export const PIPE_PREFIX = 'unity_use_'

/** Hash input and comparison form: one separator, no trailing slash, lower-case
 * (so a case-insensitive file system matches on every OS). */
export function normalizePath(path: string): string {
  return path.replaceAll('\\', '/').replace(/\/+$/, '').toLowerCase()
}

/** The 8-character lower-case hash suffix of a project path. */
export function hashSuffix(fullPath: string): string {
  return createHash('sha256').update(normalizePath(fullPath), 'utf-8').digest('hex').slice(0, 8)
}

/** Whether `pipeName` ends in `_<8 hex>`. Shortest legal form: one character of
 * base name, `_`, then the hash — true for a bare base name too. */
export function hasHashSuffix(pipeName: string): boolean {
  if (pipeName.length < 10) return false
  if (pipeName[pipeName.length - 9] !== '_') return false
  return /^[0-9a-fA-F]{8}$/.test(pipeName.slice(-8))
}

/** `pipeName` without its hash suffix (unchanged when it has none). A project
 * that merely ends in eight hex characters (`unity_use_deadbeef`) would strip
 * down to the bare prefix — that one is left alone. */
export function stripHashSuffix(pipeName: string): string {
  if (!hasHashSuffix(pipeName)) return pipeName
  const stripped = pipeName.slice(0, -9)
  return stripped.length === 0 || stripped === 'unity_use' ? pipeName : stripped
}

/** The project base name behind a pipe name: drops an optional `\\.\pipe\` or
 * `/tmp/` prefix, the `unity_use_` prefix and the hash suffix. */
export function baseNameOf(pipeName: string): string {
  let name = pipeName
  if (name.startsWith('\\\\.\\pipe\\')) name = name.slice('\\\\.\\pipe\\'.length)
  else if (name.startsWith('/tmp/')) name = name.slice('/tmp/'.length)
  if (name.startsWith(PIPE_PREFIX)) name = name.slice(PIPE_PREFIX.length)
  return stripHashSuffix(name)
}

/** The pipe producers' rule: letters, digits and `_` stay, everything else
 * becomes `_`, lower-cased. */
export function sanitize(name: string): string {
  let out = ''
  for (const c of name) out += c === '_' || /\p{L}|\p{Nd}/u.test(c) ? c : '_'
  return out.toLowerCase()
}

/** `~` and `~/` expanded to the user profile — a shell-shaped argument is
 * common, and path resolution alone does not do it. */
export function expandUserPath(path: string): string {
  if (path === '~') return homedir()
  if (path.startsWith('~/') || path.startsWith('~\\')) return join(homedir(), path.slice(2))
  return path
}

/** Two paths that name the same location. */
export function samePath(cwd: string, a: string, b: string): boolean {
  return normalizeRealPath(cwd, a) === normalizeRealPath(cwd, b)
}

/** Whether the project root contains the directory: equal, or an ancestor of it.
 * The reverse does not count — standing in a folder that holds several
 * projects is no reason to pick one. */
export function pathContains(cwd: string, projectPath: string, dir: string): boolean {
  const project = normalizeRealPath(cwd, projectPath)
  const target = normalizeRealPath(cwd, dir)
  if (project.length === 0 || target.length === 0) return project === target
  if (project === target) return true
  // Segment-aligned prefix: /a/b covers /a/b/c but not /a/bc
  return target.startsWith(`${project}/`)
}

/** An absolute, normalized path, with every link (junction, symlink) on the way
 * — leaf OR ancestor — followed to its final target, so the same project matches
 * however it was reached. The ancestor half matters on macOS (/var, /tmp are
 * symlinks): a path whose LEAF is not a link still needs /var resolved to
 * /private/var before two spellings of one place compare equal. */
function normalizeRealPath(cwd: string, path: string): string {
  let full = resolve(cwd, path)
  try {
    full = realpathSync(full)
  } catch {
    // The path does not exist (yet): resolve the deepest existing ancestor and
    // keep the tail verbatim — a planned cwd must not lose ancestor resolution
    // (pathContains often sees directories that are about to be created)
    const parsed = parse(full)
    const base = parsed.dir === full ? full : normalizeRealPath(cwd, parsed.dir)
    full = join(base, parsed.base)
  }
  return normalizePath(full)
}
