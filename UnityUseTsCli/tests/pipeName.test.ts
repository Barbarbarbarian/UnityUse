/** Pipe naming and project-path comparison, decided by the same table as the
 * C# engine (tools/ConnectionLogicTests.cs, sections 1–4 and 9): both engines
 * must agree on what a pipe name or a project path means. */

import assert from 'node:assert/strict'
import { createHash, randomBytes } from 'node:crypto'
import { mkdirSync, mkdtempSync, rmSync, symlinkSync, unlinkSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { homedir } from 'node:os'
import { join, sep } from 'node:path'
import { test } from 'node:test'
import { baseNameOf, expandUserPath, hasHashSuffix, hashSuffix, normalizePath, pathContains, samePath, sanitize, stripHashSuffix } from '../src/connection/pipeName.ts'

const cwd = tmpdir()
/** A native absolute path under the temp root. */
const at = (...parts: string[]): string => join(cwd, ...parts)

test('hashSuffix: 8 lower-case hex characters over the normalized path', () => {
  const hash = hashSuffix('/Users/z/Dev/MyGame')
  assert.equal(hash.length, 8)
  assert.equal(hash, hashSuffix('/Users/z/Dev/MyGame'))
  assert.equal(hash, hashSuffix('/Users/z/Dev/MyGame/'), 'a trailing separator')
  assert.equal(hash, hashSuffix('\\Users\\z\\Dev\\MyGame'), 'the other separator')
  assert.equal(hash, hashSuffix('/Users/Z/DEV/mygame'), 'case')
  assert.notEqual(hash, hashSuffix('/Users/z/Dev/MyGame2'))
  assert.match(hash, /^[0-9a-f]{8}$/)
  const reference = createHash('sha256').update('/users/z/dev/mygame', 'utf-8').digest('hex')
  assert.equal(hash, reference.slice(0, 8), 'the first four bytes of the reference SHA-256')
})

test('normalizePath: one separator, no trailing separator, lower-case', () => {
  assert.equal(normalizePath('C:\\Dev\\MyGame\\\\'), 'c:/dev/mygame')
  assert.equal(normalizePath('/a/b///'), '/a/b')
  assert.equal(normalizePath('/'), '')
})

test('hasHashSuffix / stripHashSuffix: only a base name and 8 hex characters', () => {
  const hash = hashSuffix('/Users/z/Dev/MyGame')
  assert.equal(hasHashSuffix(`unity_use_mygame_${hash}`), true)
  assert.equal(hasHashSuffix('unity_use_mygame'), false)
  assert.equal(hasHashSuffix('unity_use_abc'), false, 'a short name')
  assert.equal(hasHashSuffix('unity_use_mygame_1234567'), false, '7 hex characters')
  assert.equal(hasHashSuffix('unity_use_mygame_123456789'), false, '9 characters')
  assert.equal(hasHashSuffix('unity_use_mygame_1234567g'), false, 'not hex')
  assert.equal(hasHashSuffix('unity_use_mygame_ABCDEF12'), true, 'upper-case hex is hex')
  // A project name that merely ends in eight hex characters would strip down to the bare prefix: left alone
  assert.equal(stripHashSuffix('unity_use_deadbeef'), 'unity_use_deadbeef')
  assert.equal(stripHashSuffix('unity_use_test1234'), 'unity_use_test1234')
  assert.equal(stripHashSuffix(`unity_use_mygame_${hash}`), 'unity_use_mygame')
  assert.equal(stripHashSuffix('unity_use_mygame'), 'unity_use_mygame')
})

test('baseNameOf: drops the platform prefix, the unity_use_ prefix and the hash suffix', () => {
  assert.equal(baseNameOf('\\\\.\\pipe\\unity_use_mygame_ab12cd34'), 'mygame')
  assert.equal(baseNameOf('/tmp/unity_use_mygame_ab12cd34'), 'mygame')
  assert.equal(baseNameOf('unity_use_mygame'), 'mygame')
  assert.equal(baseNameOf('unity_use_runtime_myapp'), 'runtime_myapp')
  assert.equal(baseNameOf('unity_use_runtime_myapp_ab12cd34'), 'runtime_myapp')
})

test('sanitize: the pipe producers\' rule — letters, digits and _ stay, everything else becomes _, lower-case', () => {
  assert.equal(sanitize('My Game!'), 'my_game_')
  assert.equal(sanitize('我的游戏'), '我的游戏')
  assert.equal(sanitize('./fakegame'), '__fakegame')
  assert.equal(sanitize('C:\\Dev'), 'c__dev')
})

test('pathContains: equal or an ancestor, segment-aligned, never the reverse', () => {
  assert.equal(pathContains(cwd, '/a/b', '/a/b'), true)
  assert.equal(pathContains(cwd, '/a/b', '/a/b/c'), true)
  assert.equal(pathContains(cwd, '/a/b', '/a/b/c/d/e'), true)
  assert.equal(pathContains(cwd, '/a/b/c', '/a/b'), false, 'the working directory being the ancestor decides nothing')
  assert.equal(pathContains(cwd, '/a/b', '/a/bc'), false, '/a/b does not cover /a/bc')
  assert.equal(pathContains(cwd, '/a/b', '/a2/b'), false, 'a sibling')
  assert.equal(pathContains(cwd, '/a/b', '/x/y'), false, 'unrelated')
  assert.equal(pathContains(cwd, '/a/b/', '/a/b/c/'), true, 'trailing separators')
  assert.equal(pathContains(cwd, '/A/B', '/a/b/c'), true, 'case does not matter on any OS')
  // Either separator — spelled without the platform's own: on POSIX a leading
  // backslash would not be a root, so only the separators after it are swapped
  const either = at('Dev', 'MyGame')
  assert.equal(pathContains(cwd, `${either[0]}${either.slice(1).replaceAll(sep, '\\')}`, `${either[0]}${at('dev', 'mygame', 'Assets').slice(1).replaceAll(sep, '/')}/`), true, 'either separator')
})

test('samePath: the same location however it is written', () => {
  assert.equal(samePath(cwd, at('Dev', 'MyGame'), `${at('Dev', 'MyGame')}${sep}`), true)
  assert.equal(samePath(cwd, at('Dev', 'MyGame').toUpperCase(), at('dev', 'mygame')), true)
  assert.equal(samePath(cwd, at('Dev', 'MyGame'), at('Dev', 'MyGame2')), false)
})

test('a link (junction, symlink) is followed: the project reached through it contains the same directories', () => {
  const real = mkdtempSync(join(cwd, 'unityuse-link-test-'))
  const link = `${real}-link`
  try {
    const assets = join(real, 'Assets')
    mkdirSync(assets)
    symlinkSync(real, link, process.platform === 'win32' ? 'junction' : 'dir')
    assert.ok(pathContains(assets, link, assets), 'the link names the project, the working directory is inside the real one')
    assert.ok(samePath(assets, real, link))
  } finally {
    // The link first: a recursive delete must never walk into what it points at
    try {
      unlinkSync(link)
    } catch {
      // never created
    }
    rmSync(real, { recursive: true, force: true })
  }
})

// NU-203: an ANCESTOR link must resolve too — a path whose leaf is not a link still
// compares equal to its through-the-link spelling (macOS /var, /tmp are such ancestors;
// a junction as the parent plays the same shape on Windows)
test('an ancestor link is resolved: the project reached through it matches the real spelling', () => {
  const real = mkdtempSync(join(cwd, 'unityuse-ancestor-link-'))
  const link = `${real}-link`
  try {
    mkdirSync(join(real, 'proj'), { recursive: true })
    symlinkSync(real, link, process.platform === 'win32' ? 'junction' : 'dir')
    const throughLink = join(link, 'proj')
    const real_ = join(real, 'proj')
    assert.ok(samePath(cwd, real_, throughLink), 'same place through the ancestor link')
    assert.ok(pathContains(cwd, real_, join(throughLink, 'sub')), 'contains through the ancestor link')
  } finally {
    try {
      unlinkSync(link)
    } catch {
      // never created
    }
    rmSync(real, { recursive: true, force: true })
  }
})

// NU-203, second shape: a link whose TARGET is itself spelled through a link —
// any absolute link created under macOS /var or /tmp — still resolves to the
// real spelling. Built anywhere: a directory under an ancestor link, linked
// again through that ancestor. The other separator is checked THROUGH the
// ancestor link on purpose: only that spelling makes a separator bug visible
// on a machine whose temp root has no link on the way (Linux CI, Windows)
test('a link whose target is spelled through an ancestor link, and the other separator, resolve to the real spelling', () => {
  const real = mkdtempSync(join(cwd, 'unityuse-nested-link-'))
  const link = `${real}-link`
  const dir = join(real, 'proj')
  const viaLink = join(link, 'proj')
  const leafLink = `${viaLink}-link`
  const isWindows = process.platform === 'win32'
  // The other separator; the first character is left alone (on POSIX a leading
  // backslash is not a root)
  const spelled = (p: string): string => (isWindows ? p.replaceAll(sep, '/') : p[0] + p.slice(1).replaceAll(sep, '\\'))
  try {
    mkdirSync(dir, { recursive: true })
    symlinkSync(real, link, isWindows ? 'junction' : 'dir')
    symlinkSync(viaLink, leafLink, isWindows ? 'junction' : 'dir')
    assert.ok(samePath(cwd, dir, leafLink), 'the leaf link, whose target goes through the ancestor link')
    assert.ok(samePath(cwd, viaLink, leafLink), 'both sides through links')
    assert.ok(pathContains(cwd, dir, join(leafLink, 'sub')), 'contains through both links')
    assert.ok(samePath(cwd, spelled(viaLink), dir), 'the other separator, through the ancestor link')
    assert.ok(pathContains(cwd, dir, spelled(join(viaLink, 'sub'))), 'the other separator, on a tail that does not exist yet')
    assert.ok(pathContains(cwd, spelled(dir), join(leafLink, 'sub')), 'the other separator as the ancestor, the link as the descendant')
  } finally {
    // The links first (innermost first): a recursive delete must never walk into what they point at
    for (const l of [leafLink, link]) {
      try {
        unlinkSync(l)
      } catch {
        // never created
      }
    }
    rmSync(real, { recursive: true, force: true })
  }
})

test('expandUserPath: ~ and ~/ to the user profile, anything else untouched', () => {
  assert.equal(expandUserPath('~'), homedir())
  assert.equal(expandUserPath('~/x'), join(homedir(), 'x'))
  assert.equal(expandUserPath('~\\x'), join(homedir(), 'x'))
  const plain = `unityuse-${randomBytes(4).toString('hex')}`
  assert.equal(expandUserPath(plain), plain)
})
