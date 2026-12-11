/** `.unityuse/connection`: what is saved, what is read back, and what is said
 * about a file that cannot be used (UnityUseCore's ConfigManager — the C#
 * decision table's section 10, and the C# source). */

import assert from 'node:assert/strict'
import { existsSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { test } from 'node:test'
import { clearConnection, connectionPath, isTcp, parseConnectionConfig, saveConnection, tryLoadConnection } from '../src/connection/config.ts'
import type { ConnectionConfig } from '../src/connection/config.ts'
import { makeHarness } from './helpers.ts'
import type { Harness } from './helpers.ts'

const NOTHING: ConnectionConfig = { name: '', host: null, port: null, token: null, projectPath: null }

test('legacy forms: a bare pipe name, or host:port', () => {
  assert.deepEqual(parseConnectionConfig(''), NOTHING)
  assert.deepEqual(parseConnectionConfig('unity_use_legacy'), { ...NOTHING, name: 'unity_use_legacy' })
  assert.deepEqual(parseConnectionConfig('1.2.3.4:62211'), { ...NOTHING, name: '1.2.3.4:62211', host: '1.2.3.4', port: 62211 })
  // A colon that does not split into host and port is just part of the name
  assert.deepEqual(parseConnectionConfig('host:abc'), { ...NOTHING, name: 'host:abc' })
  assert.deepEqual(parseConnectionConfig('a:1:2'), { ...NOTHING, name: 'a:1:2' })
  assert.deepEqual(parseConnectionConfig('host:99999999999'), { ...NOTHING, name: 'host:99999999999' }, 'out of int32 range')
})

test('isTcp: host and port together, nothing less', () => {
  assert.equal(isTcp({ ...NOTHING, host: 'h' }), false)
  assert.equal(isTcp({ ...NOTHING, port: 1 }), false)
  assert.equal(isTcp({ ...NOTHING, host: '', port: 1 }), false)
  assert.equal(isTcp({ ...NOTHING, host: 'h', port: 1 }), true)
})

function writeConfig(dir: string, content: string): void {
  mkdirSync(join(dir, '.unityuse'), { recursive: true })
  writeFileSync(join(dir, '.unityuse', 'connection'), content)
}

async function withConfigFile(content: string | null, run: (harness: Harness) => Promise<void>): Promise<void> {
  const harness = await makeHarness()
  try {
    if (content !== null) writeConfig(harness.dir, content)
    await run(harness)
  } finally {
    harness.close()
  }
}

test('no file: nothing saved and no problem', async () => {
  await withConfigFile(null, async ({ ctx }) => {
    assert.deepEqual(tryLoadConnection(ctx), { config: null, problem: null })
  })
})

test('the JSON form round-trips and is written exactly as the C# engine writes it', async () => {
  await withConfigFile(null, async ({ ctx, dir }) => {
    const saved: ConnectionConfig = { name: 'unity_use_mygame_ab12cd34', host: null, port: null, token: 'secret', projectPath: '/Users/z/Dev/MyGame' }
    const note = saveConnection(ctx, saved)
    assert.equal(
      readFileSync(connectionPath(ctx), 'utf-8'),
      '{"name":"unity_use_mygame_ab12cd34","host":null,"port":null,"is_tcp":false,"token":"secret","project_path":"/Users/z/Dev/MyGame"}',
    )
    assert.deepEqual(tryLoadConnection(ctx).config, saved)
    assert.equal(saveConnection(ctx, saved), null, 'the directory exists: nothing to announce the second time')
    assert.ok(
      note !== null
      && note.startsWith(
        `[unityuse] connection dir created: ${join(dir, '.unityuse')} (it follows the process CWD — verify this is your intended working root) `
          + `| keep it out of version control: add '.unityuse/' to .gitignore`,
      ),
      `the note names the directory it created: ${note}`,
    )
    assert.deepEqual(readdirSync(join(dir, '.unityuse')), ['connection'], 'the atomic write leaves no .tmp behind')

    const tcp: ConnectionConfig = { name: '1.2.3.4:62211', host: '1.2.3.4', port: 62211, token: null, projectPath: null }
    saveConnection(ctx, tcp)
    assert.equal(
      readFileSync(connectionPath(ctx), 'utf-8'),
      '{"name":"1.2.3.4:62211","host":"1.2.3.4","port":62211,"is_tcp":true,"token":null,"project_path":null}',
      'is_tcp is derived and written for other readers',
    )
    const loaded = tryLoadConnection(ctx).config
    assert.deepEqual(loaded, tcp)
    assert.equal(isTcp(loaded!), true)
  })
})

test('the legacy text forms still read, with no project path', async () => {
  await withConfigFile('unity_use_legacy', async ({ ctx }) => {
    assert.deepEqual(tryLoadConnection(ctx), { config: { ...NOTHING, name: 'unity_use_legacy' }, problem: null })
  })
  await withConfigFile('  1.2.3.4:62211\r\n', async ({ ctx }) => {
    assert.deepEqual(tryLoadConnection(ctx), { config: { ...NOTHING, name: '1.2.3.4:62211', host: '1.2.3.4', port: 62211 }, problem: null })
  })
  // Only text that starts with "{" is read as JSON; anything else is a name, as it always was
  await withConfigFile('[1,2]', async ({ ctx }) => {
    assert.deepEqual(tryLoadConnection(ctx), { config: { ...NOTHING, name: '[1,2]' }, problem: null })
  })
})

test('an empty file is a problem, not "nothing saved"', async () => {
  await withConfigFile('  \n', async ({ ctx, dir }) => {
    const { config, problem } = tryLoadConnection(ctx)
    assert.equal(config, null)
    assert.equal(problem, `.unityuse/connection is empty (${join(dir, '.unityuse', 'connection')})`)
  })
})

test('broken JSON is a problem that names the file and the way out', async () => {
  for (const content of ['{"name":"unity_use_x",', '{', '{"name":"a"} trailing']) {
    await withConfigFile(content, async ({ ctx, dir }) => {
      const { config, problem } = tryLoadConnection(ctx)
      assert.equal(config, null, content)
      assert.ok(problem !== null, content)
      assert.ok(problem!.startsWith(`.unityuse/connection is not valid JSON (${join(dir, '.unityuse', 'connection')}): `), problem!)
      assert.ok(problem!.endsWith(' — re-pair to rewrite it'), problem!)
    })
  }
})

test('JSON with a field of the wrong type is a problem too — it is never taken for a pipe name', async () => {
  for (const content of ['{"name":5}', '{"port":"62211"}', '{"port":1.5}', '{"port":99999999999}', '{"token":false}', '{"host":7}', '{"project_path":[]}']) {
    await withConfigFile(content, async ({ ctx }) => {
      const { config, problem } = tryLoadConnection(ctx)
      assert.equal(config, null, content)
      assert.match(problem ?? 'no problem reported', /^\.unityuse\/connection is not valid JSON \(/, content)
    })
  }
})

test('fields that are absent or null read as "not set"; unknown fields are ignored', async () => {
  await withConfigFile('{"name":"unity_use_x","host":null,"port":null,"token":null,"project_path":null}', async ({ ctx }) => {
    assert.deepEqual(tryLoadConnection(ctx), { config: { ...NOTHING, name: 'unity_use_x' }, problem: null })
  })
  await withConfigFile('{"port":62211,"host":"h","extra":"ignored"}', async ({ ctx }) => {
    assert.deepEqual(tryLoadConnection(ctx), { config: { ...NOTHING, host: 'h', port: 62211 }, problem: null })
  })
})

test('clear removes the saved connection, and clearing again is harmless', async () => {
  await withConfigFile('unity_use_legacy', async ({ ctx }) => {
    clearConnection(ctx)
    assert.deepEqual(tryLoadConnection(ctx), { config: null, problem: null })
    assert.equal(existsSync(connectionPath(ctx)), false)
    clearConnection(ctx)
  })
})
