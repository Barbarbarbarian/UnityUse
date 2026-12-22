/** Which instance a `pair` argument (or none) means — the C# engine's decision
 * table (tools/ConnectionLogicTests.cs, sections 5–9), run against this engine's
 * resolver: the two must always pick the same instance. Pure functions, no
 * sockets: every instance is hand-built. */

import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { homedir, tmpdir } from 'node:os'
import { join } from 'node:path'
import { test } from 'node:test'
import type { CliIo } from '../src/io.ts'
import { run } from '../src/run.ts'
import type { ConnectionConfig } from '../src/connection/config.ts'
import { baseNameOf } from '../src/connection/pipeName.ts'
import { formatCandidates, posixDrivePath, resolvePairTarget, reresolveConfig, splitHostPort } from '../src/connection/pairing.ts'
import { isRemote } from '../src/connection/types.ts'
import type { PipeInfo } from '../src/connection/types.ts'
import { cleanEnv, GOLDEN_DIR, setupCase, teardownCase } from './golden.ts'

const root = tmpdir()
const at = (...parts: string[]): string => join(root, ...parts)
const MYGAME = at('Dev', 'MyGame')
const BIOMED = at('Dev', 'BioMed')

function pipe(name: string, projectPath: string | null = null, extra: Partial<PipeInfo> = {}): PipeInfo {
  return {
    name,
    projectName: baseNameOf(name),
    host: null,
    port: null,
    version: 1,
    projectPath,
    unityVersion: null,
    isEditor: null,
    responding: null,
    ...extra,
  }
}

const MY = pipe('unity_use_mygame_ab12cd34', MYGAME)
const BIO = pipe('unity_use_biomed_ef987612', BIOMED)
const probed = [MY, BIO]

test('host:port is tried first; a Windows drive path or a non-numeric port is not host:port', () => {
  const target = resolvePairTarget(root, '192.168.1.50:62211', probed)
  assert.equal(target.kind, 'tcp-explicit')
  assert.equal(target.tcpHost, '192.168.1.50')
  assert.equal(target.tcpPort, 62211)
  assert.notEqual(resolvePairTarget(root, 'C:\\Dev', probed).kind, 'tcp-explicit')
  assert.equal(resolvePairTarget(root, 'h:p', probed).kind, 'not-found')
})

test('an exact pipe name, with or without the device prefix; a pre-hash bare name by hash-stripped equality', () => {
  const exact = resolvePairTarget(root, 'unity_use_mygame_ab12cd34', probed)
  assert.equal(exact.kind, 'exact-pipe')
  assert.equal(exact.pipe?.name, 'unity_use_mygame_ab12cd34')
  assert.equal(resolvePairTarget(root, '\\\\.\\pipe\\unity_use_mygame_ab12cd34', probed).kind, 'exact-pipe')
  const legacy = resolvePairTarget(root, 'unity_use_mygame', probed)
  assert.equal(legacy.kind, 'exact-pipe')
  assert.equal(legacy.pipe?.name, 'unity_use_mygame_ab12cd34')
  // Two projects whose names strip to the same base: an ambiguity, never a choice
  const sameBase = [pipe('unity_use_my_game_ab12cd34', '/x/MyGame'), pipe('unity_use_my_game_99887766', '/y/my_game')]
  assert.equal(resolvePairTarget(root, 'unity_use_my_game', sameBase).kind, 'ambiguous')
})

test('project path: exact, then a segment-aligned suffix; a bare name never matches as a substring', () => {
  const exact = resolvePairTarget(root, MYGAME, probed)
  assert.equal(exact.kind, 'by-path')
  assert.equal(exact.pipe?.projectName, 'mygame')
  const suffix = resolvePairTarget(root, 'Dev/MyGame', probed)
  assert.equal(suffix.kind, 'by-path')
  assert.equal(suffix.pipe?.projectName, 'mygame')
  const bare = resolvePairTarget(root, 'mygame', probed)
  assert.ok(bare.kind === 'by-path' || bare.kind === 'by-name', `a bare name lands on the right project either way (got ${bare.kind})`)
  assert.equal(bare.pipe?.projectName, 'mygame')
  const tricky = [pipe('unity_use_mygame2_11aabbcc', at('Dev', 'MyGame2'))]
  assert.equal(resolvePairTarget(root, 'mygame', tricky).kind, 'not-found', '"mygame" must not hit MyGame2')
  assert.equal(resolvePairTarget(root, at('Dev', 'MyGame2'), probed).kind, 'not-found')
  const nobody = resolvePairTarget(root, 'nomatch', probed)
  assert.equal(nobody.kind, 'not-found')
  assert.equal(nobody.candidates.length, 2, 'not found still carries everyone, for the listing')
})

test('project path: a relative argument is a path tail and is never anchored to the working directory', () => {
  const fake = pipe('unity_use_fakegame_00112233', at('run', 'fakegame'))
  // "./fakegame" carries a separator, so the substring tier is open — and misses:
  // "./fakegame" is not a tail of "<…>/run/fakegame", and sanitize() keeps the "./"
  assert.equal(resolvePairTarget(at('run'), './fakegame', [fake]).kind, 'not-found')
  assert.equal(resolvePairTarget(at('elsewhere'), join('run', 'fakegame'), [fake]).kind, 'by-path')
  assert.equal(resolvePairTarget(at('elsewhere'), fake.projectPath!, [fake]).kind, 'by-path', 'an exact absolute path')
  assert.equal(resolvePairTarget(at('run'), at('nowhere', 'fakegame'), [fake]).kind, 'not-found', 'the same tail under another root is another path')
})

test('project path: ~ expands to the user profile', () => {
  const home = pipe('unity_use_mygame_ab12cd34', join(homedir(), 'MyGame'))
  assert.equal(resolvePairTarget(root, '~/MyGame', [home]).kind, 'by-path')
})

test('project path: a POSIX drive-letter spelling is a second reading of the argument', () => {
  // The mapping itself is platform-free (single-letter drive forms only)
  assert.equal(posixDrivePath('/c/Users/x'), 'C:\\Users/x')
  assert.equal(posixDrivePath('/mnt/c/Users/x'), 'C:\\Users/x')
  assert.equal(posixDrivePath('/C/Dev'), 'C:\\Dev')
  assert.equal(posixDrivePath('/mnt/Z/thing'), 'Z:\\thing')
  for (const path of ['', 'relative/x', '/c', '/usr/local', '/mnt/usb/thing', '/mnt/c', '/12/x', 'C:\\Dev']) {
    assert.equal(posixDrivePath(path), null, path)
  }

  // The pairing: on Windows the second reading turns /c/... into C:\... and hits
  // tier 3. On POSIX a C:\... project path is a RELATIVE path, and both engines
  // resolve it against the working directory — where the second reading lands on
  // exactly the same resolved string, so both report by-path there too (verified
  // against the C# engine's PairingPolicy on linux). Real projects on POSIX have
  // /-paths and pair by the plain reading; this synthetic one pins the shared rule.
  const windows = pipe('unity_use_mygame_ab12cd34', 'C:\\Dev\\MyGame')
  assert.equal(resolvePairTarget(root, '/c/Dev/MyGame', [windows]).kind, 'by-path')
  assert.equal(resolvePairTarget(root, '/mnt/c/Dev/MyGame', [windows]).kind, 'by-path')
  assert.equal(resolvePairTarget(root, '/c/Dev/MyGame', [windows]).pipe?.projectName, 'mygame')
  assert.equal(resolvePairTarget(root, '/usr/local', [windows]).kind, 'not-found')
  assert.equal(resolvePairTarget(root, '/mnt/usb/MyGame', [windows]).kind, 'not-found')
  // a real hit still must be a live pipe — the mapping invents nothing
  assert.equal(resolvePairTarget(root, '/c/Dev/Nowhere', [windows]).kind, 'not-found')
})

test('no argument: none / the only instance / the one containing the working directory / ambiguous', () => {
  assert.equal(resolvePairTarget(root, null, []).kind, 'none')
  const inside = resolvePairTarget(join(MYGAME, 'Assets', 'Scripts'), null, probed)
  assert.equal(inside.kind, 'cwd-unique')
  assert.equal(inside.pipe?.projectName, 'mygame')
  assert.equal(resolvePairTarget(at('Dev'), null, probed).kind, 'ambiguous', 'the parent of both projects picks neither')
  assert.equal(resolvePairTarget(at('elsewhere'), null, probed).kind, 'ambiguous', 'several instances and the working directory in none of them')
  const single = resolvePairTarget(at('elsewhere'), null, [MY])
  assert.equal(single.kind, 'single')
  assert.equal(single.pipe, MY)
})

test('no argument: a lone remote Player is "the only instance", and remote instances take part in the cwd rule', () => {
  const remote = pipe('unity_use_runtime_app_1234abcd', '/builds/App', { host: '10.0.0.5', port: 62211 })
  const lone = resolvePairTarget(at('elsewhere'), null, [remote])
  assert.equal(lone.kind, 'single')
  assert.equal(isRemote(lone.pipe!), true)
  const disambiguated = resolvePairTarget('/builds/App', null, [...probed, remote])
  assert.equal(disambiguated.kind, 'cwd-unique')
  assert.equal(disambiguated.pipe, remote)
})

test('reresolveConfig: a saved name that vanished moves to the same project, and only on a unique match', () => {
  const legacy: ConnectionConfig = { name: 'unity_use_mygame', host: null, port: null, token: null, projectPath: null }
  const healedLegacy = reresolveConfig(legacy, probed, root)
  assert.equal(healedLegacy?.name, 'unity_use_mygame_ab12cd34')
  assert.equal(healedLegacy?.projectPath, MYGAME)
  const named: ConnectionConfig = { name: 'unity_use_mygame_ab12cd34', host: null, port: null, token: null, projectPath: MYGAME }
  assert.equal(
    reresolveConfig(named, [pipe('unity_use_mygame_9988ccdd', MYGAME)], root)?.name,
    'unity_use_mygame_9988ccdd',
    'the same project under a new hash',
  )
  assert.equal(reresolveConfig(named, probed, root), null, 'the saved name is still live: nothing to heal')
  assert.equal(reresolveConfig(named, [], root), null, 'no instance at all')
  const tcp: ConnectionConfig = { name: '1.2.3.4:62211', host: '1.2.3.4', port: 62211, token: null, projectPath: null }
  assert.equal(reresolveConfig(tcp, probed, root), null, 'a TCP config is never renamed')
  assert.equal(reresolveConfig(legacy, [...probed, pipe('unity_use_mygame_feed1234', '/Elsewhere/MyGame')], root), null, 'two projects of that base name')
  const moved: ConnectionConfig = { name: 'unity_use_mygame_ab12cd34', host: null, port: null, token: null, projectPath: at('Dev', 'Moved') }
  assert.equal(reresolveConfig(moved, probed, root), null, 'the stored path matches nothing: the project moved or closed — no guessing by name')
  const healed = reresolveConfig(named, [pipe('unity_use_other_1111aaaa', '/Other'), pipe('unity_use_mygame_9988ccdd', MYGAME)], root)
  assert.equal(healed?.token, null)
  assert.equal(healed?.projectPath, MYGAME)
})

test('splitHostPort: a host and a port 1–65535, nothing else', () => {
  assert.deepEqual(splitHostPort('localhost:62211'), ['localhost', 62211])
  assert.equal(splitHostPort('host:0'), null)
  assert.equal(splitHostPort('host:99999'), null)
  assert.equal(splitHostPort(':62211'), null)
  assert.equal(splitHostPort('a:b:c'), null, 'one colon, as before IPv6 came along')
  assert.equal(splitHostPort('host'), null)
  // int.TryParse tolerances on the port; the host is taken as written
  assert.deepEqual(splitHostPort(' host : +007 '), [' host ', 7])
})

test('formatCandidates: base name, project path, remote endpoint, liveness', () => {
  const local = pipe('unity_use_mygame_ab12cd34', MYGAME)
  const remote = pipe('unity_use_runtime_app_1234abcd', '/builds/App', { host: '10.0.0.5', port: 62211 })
  const silent = { ...pipe('unity_use_hung_00000000', at('hung')), responding: false }
  assert.equal(
    formatCandidates([local, remote, silent]),
    `  1. mygame  ${MYGAME}\n  2. runtime_app  /builds/App  (10.0.0.5:62211)\n  3. hung  ${at('hung')}  [not responding]`,
  )
})

test('pair with no argument and several candidates, --json: a typed envelope whose message lists them', async () => {
  // The text twin is a golden case. This one cannot be: the listing names every
  // live instance, and under --json it sits inside a JSON string that no
  // normalization should rewrite. What holds on any machine is asserted here.
  const rig = await setupCase({ id: 'pair-ambiguous-json-probe', argv: ['--json', 'pair'], unity: [{ name: 'zzprobe' }, { name: 'zzother' }] })
  let stdout = ''
  let stderr = ''
  const io: CliIo = {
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
  try {
    const exitCode = await run(rig.argv, io, { cwd: rig.dir, env: cleanEnv(), log: { fileLog: () => {}, trace: () => {} } })
    assert.equal(exitCode, 3)
    assert.equal(stdout, '', 'stdout stays empty on a local failure')
    const envelope = JSON.parse(stderr) as { success: boolean; error: { message: string; type: string; exit_code: number; retryable: boolean } }
    assert.equal(envelope.success, false)
    assert.equal(envelope.error.type, 'connection')
    assert.equal(envelope.error.exit_code, 3)
    assert.equal(envelope.error.retryable, true)
    const lines = envelope.error.message.split('\n')
    assert.equal(
      lines[0],
      `${lines.length - 1} live instances match (the working directory does not uniquely identify one) — specify one: pair <project-path-or-pipe-name>`,
    )
    for (const name of ['zzprobe', 'zzother']) {
      const line = lines.slice(1).find((candidate) => candidate.includes(`. ${name}  `))
      assert.ok(line !== undefined, `${name} is listed`)
      assert.ok(line!.endsWith(join(rig.dir, name)), `${name} is listed with its project path`)
      assert.match(line!, /^ {2}\d+\. /)
    }
  } finally {
    await teardownCase(rig)
  }
})

test('the text twin of that ambiguity is recorded from the C# engine, listing the scripted instances only', () => {
  const record = JSON.parse(readFileSync(join(GOLDEN_DIR, 'pair-ambiguous.json'), 'utf-8')) as { stderr: string }
  assert.equal(
    record.stderr,
    'Error: <N> live instances match (the working directory does not uniquely identify one) — specify one: pair <project-path-or-pipe-name>\n'
      + '  1. fakegame  <PROJECT:fakegame>\n'
      + '  2. othergame  <PROJECT:othergame>\n',
  )
})
