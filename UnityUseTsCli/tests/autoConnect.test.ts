/** Getting a connected instance for a command, and running the command on it
 * (UnityCommandBase's GetConnectedAsync / ExecuteWithConnectionAsync).
 *
 * Which instance a command talks to is decided here, and most of the decision
 * branches PRINT THE WHOLE INSTANCE LIST — so on a machine with real Editors
 * running they cannot be recorded as goldens. Discovery is therefore scripted
 * for those branches (ConnectOptions.discover), while the connections it ends
 * up making are real: a scripted instance is a listening one. */

import assert from 'node:assert/strict'
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { test } from 'node:test'
import { getConnected, runWithConnection, runWithConnectionValue } from '../src/connection/autoConnect.ts'
import type { ConnectOptions } from '../src/connection/autoConnect.ts'
import { connectionPath } from '../src/connection/config.ts'
import { TransientConnectionError } from '../src/connection/errors.ts'
import { ExitNow } from '../src/context.ts'
import type { PipeInfo } from '../src/connection/types.ts'
import { startFakeUnity } from './fake-unity.ts'
import type { FakeInstance, FakeUnity } from './fake-unity.ts'
import { makeHarness, reserveReleasedPort } from './helpers.ts'
import type { Harness } from './helpers.ts'

const NOT_PROCESSING =
  'Unity is not processing commands: the pipe is alive and accepts connections, but the editor main loop is not pumping '
  + '(modal dialog? synchronous import or long-running main-thread work? process suspended?). Dismiss any modal dialog '
  + 'and check the editor/main-thread state, then retry.'
const PLAYER: FakeInstance = { name: 'playerbuild', tcp: true, ping: { is_editor: false, editor_interaction_mode: null, package_is_link: null, package_path: null } }
const CONNECTION_FACTS = ['Unity version: 2022.3.62f3c1', 'Render pipeline: URP', 'Current scene: SampleScene']

/** A working directory, the scripted instances listening in it, and its saved pairing. */
interface Scene {
  readonly harness: Harness
  readonly dir: string
  readonly fake: FakeUnity
  /** Overwrites `.unityuse/connection` with these fields. */
  save(fields: Record<string, unknown>): void
  /** The saved pairing as it stands, or null when there is none. */
  saved(): Record<string, unknown> | null
}

async function scene(
  instances: readonly FakeInstance[],
  run: (scene: Scene) => Promise<void>,
  json = false,
  env: Readonly<Record<string, string>> = {},
): Promise<void> {
  const harness = await makeHarness({ json, env })
  const fake = await startFakeUnity(instances, harness.dir)
  const path = connectionPath(harness.ctx)
  try {
    await run({
      harness,
      dir: harness.dir,
      fake,
      save: (fields) => {
        mkdirSync(join(harness.dir, '.unityuse'), { recursive: true })
        writeFileSync(path, JSON.stringify(fields))
      },
      saved: () => (existsSync(path) ? (JSON.parse(readFileSync(path, 'utf-8')) as Record<string, unknown>) : null),
    })
  } finally {
    await fake.close()
    harness.close()
  }
}

/** Discovery that always reports exactly these instances, and short waits. */
function seeing(list: readonly PipeInfo[]): ConnectOptions {
  return { discover: async () => [...list], listLocal: () => [...list], graceMs: 300, reconnectWaitMs: 10, transientRetryWaitMs: 10 }
}

/** A saved pairing as the C# engine writes it, minus `is_tcp` (derived when read). */
function pairing(name: string, projectPath: string | null): Record<string, unknown> {
  return { name, host: null, port: null, token: null, project_path: projectPath }
}

/** What `runWithConnection` ends with: the ExitNow carrying the exit code. */
async function endingOf(run: Promise<unknown>): Promise<ExitNow> {
  const ending = await run.then(
    () => null,
    (error: unknown) => error,
  )
  assert.ok(ending instanceof ExitNow, `the run should have ended right there, got ${String(ending)}`)
  return ending
}

test('a saved pairing whose pipe is live is used as it is — silently', async () => {
  await scene([{ name: 'savedgame' }], async ({ harness, fake, save, dir, saved }) => {
    const pipe = fake.addresses[0]!
    save(pairing(pipe, join(dir, 'savedgame')))
    const connected = await getConnected(harness.ctx)
    assert.ok(connected !== null)
    assert.equal(connected.autoConnect, false)
    assert.equal(connected.connection.pipeName, pipe)
    assert.equal(connected.result.projectName, 'savedgame')
    connected.connection.close()
    assert.equal(harness.stderr(), '', 'nothing to announce: this is the boring path')
    assert.equal(harness.stdout(), '')
    assert.deepEqual(saved(), pairing(pipe, join(dir, 'savedgame')), 'untouched')
  })
})

test('self-healing: the saved pipe name is gone, the same project is live under a new name', async () => {
  await scene([{ name: 'healedgame' }], async ({ harness, fake, save, dir, saved }) => {
    const project = join(dir, 'healedgame')
    const old = 'unity_use_healedgame_00000000'
    save(pairing(old, project))
    const connected = await getConnected(harness.ctx)
    assert.ok(connected !== null)
    assert.equal(connected.autoConnect, false)
    assert.equal(connected.connection.pipeName, fake.addresses[0], 'connected under the new name')
    connected.connection.close()
    // Said out loud: that the target changed, and to what
    assert.equal(harness.stderr(), `(re-paired by project path: '${old}' -> '${fake.addresses[0]}' — ${project})\n`)
    assert.deepEqual(saved(), { ...pairing(fake.addresses[0]!, project), is_tcp: false }, 'the saved pairing follows')
  })
})

test('a saved pairing that is gone for good is bypassed for the only instance — loudly, with the reason', async () => {
  await scene([{ name: 'onlygame' }], async ({ harness, fake, save, dir, saved }) => {
    const gone = 'unity_use_gonegame_00000000'
    const project = join(dir, 'gonegame')
    save(pairing(gone, project))
    const connected = await getConnected(harness.ctx, seeing([fake.info(0)]))
    assert.ok(connected !== null)
    assert.equal(connected.autoConnect, true)
    connected.connection.close()
    const bypass = `saved connection '${gone}' points at project '${project}' which is not live (closed or moved)`
    assert.equal(
      harness.stderr(),
      `(${bypass}; falling back to auto-pairing — run 'pair <project-path-or-pipe-name>' to switch permanently)\n`
        + `Auto-connecting to: onlygame (${join(dir, 'onlygame')}) — replacing the unavailable saved pairing ('${gone}')\n`
        + `${CONNECTION_FACTS.join('\n')}\n`,
    )
    assert.equal(harness.stdout(), '', 'the directory already existed: nothing to report')
    assert.deepEqual(saved(), { ...pairing(fake.addresses[0]!, join(dir, 'onlygame')), is_tcp: false }, 'the new choice is saved')
  })
})

test('the same bypass, when the saved pairing simply never answered again', async () => {
  await scene([{ name: 'onlygame' }], async ({ harness, fake, save }) => {
    const gone = 'unity_use_gonegame_00000000'
    save(pairing(gone, null))
    const connected = await getConnected(harness.ctx, seeing([fake.info(0)]))
    assert.ok(connected !== null)
    connected.connection.close()
    const [first, announced, ...facts] = harness.stderrLines()
    assert.equal(
      first,
      `(saved connection '${gone}' did not match any live instance after the 20s grace window (reload longer than usual / not responding); `
        + "falling back to auto-pairing — run 'pair <project-path-or-pipe-name>' to switch permanently)",
    )
    assert.equal(announced, `Auto-connecting to: onlygame (${join(harness.dir, 'onlygame')}) — replacing the unavailable saved pairing ('${gone}')`)
    assert.deepEqual(facts, CONNECTION_FACTS)
  })
})

test('no saved pairing, one instance: auto-pair to it, announce it, save it', async () => {
  await scene([{ name: 'onlygame' }], async ({ harness, fake, saved }) => {
    const connected = await getConnected(harness.ctx, seeing([fake.info(0)]))
    assert.ok(connected !== null)
    assert.equal(connected.autoConnect, true)
    connected.connection.close()
    const project = join(harness.dir, 'onlygame')
    assert.equal(harness.stderr(), `Auto-connecting to: onlygame (${project})\n${CONNECTION_FACTS.join('\n')}\n`)
    // First save: the directory was created for this pairing, and that is said with the full path
    assert.equal(
      harness.stdout(),
      `[unityuse] connection dir created: ${join(harness.dir, '.unityuse')} (it follows the process CWD — verify this is your intended working root) `
        + "| keep it out of version control: add '.unityuse/' to .gitignore\n",
    )
    assert.deepEqual(saved(), { ...pairing(fake.addresses[0]!, project), is_tcp: false })
  })
})

test('several instances and the working directory inside exactly one: that one, and the others are mentioned', async () => {
  await scene([{ name: 'cwdgame', projectIsRunDir: true }, { name: 'othergame' }], async ({ harness, fake, saved }) => {
    // Discovered in the other order on purpose: the working directory decides, not the list
    const connected = await getConnected(harness.ctx, seeing([fake.info(1), fake.info(0)]))
    assert.ok(connected !== null)
    assert.equal(connected.connection.pipeName, fake.addresses[0])
    connected.connection.close()
    const [announcement, ...facts] = harness.stderrLines()
    assert.equal(announcement, `Auto-connecting to: cwdgame (${harness.dir}) — 1 other instance(s) live; use 'pair <project-path-or-pipe-name>' to switch`)
    assert.deepEqual(facts, CONNECTION_FACTS)
    assert.equal(saved()?.['name'], fake.addresses[0])
  })
})

test('several instances and the working directory in none of them: an error that lists them all', async () => {
  await scene([{ name: 'alphagame' }, { name: 'betagame' }], async ({ harness, fake, saved }) => {
    assert.equal(await getConnected(harness.ctx, seeing([fake.info(0), fake.info(1)])), null)
    assert.equal(harness.ctx.exitCode, 3)
    assert.equal(
      harness.stderr(),
      'Error: Multiple Unity instances found 2 instances and the working directory does not uniquely identify one. '
        + `Specify one: pair <project-path-or-pipe-name>\n  1. alphagame  ${join(harness.dir, 'alphagame')}\n  2. betagame  ${join(harness.dir, 'betagame')}\n`,
    )
    assert.equal(saved(), null, 'no guess was saved')
  })
})

test('bypassed pairing + ambiguity: one error says both things', async () => {
  await scene([{ name: 'alphagame' }, { name: 'betagame' }], async ({ harness, fake, save, dir }) => {
    const bypass = `saved connection 'unity_use_gonegame_00000000' points at project '${join(dir, 'gonegame')}' which is not live (closed or moved)`
    save(pairing('unity_use_gonegame_00000000', join(dir, 'gonegame')))
    assert.equal(await getConnected(harness.ctx, seeing([fake.info(0), fake.info(1)])), null)
    assert.equal(harness.ctx.exitCode, 3)
    assert.equal(
      harness.stderr(),
      `(${bypass}; falling back to auto-pairing — run 'pair <project-path-or-pipe-name>' to switch permanently)\n`
        + `Error: ${bypass}; auto-pairing found 2 instances and the working directory does not uniquely identify one. `
        + `Specify one: pair <project-path-or-pipe-name>\n  1. alphagame  ${join(dir, 'alphagame')}\n  2. betagame  ${join(dir, 'betagame')}\n`,
    )
  })
})

test('no instance at all', async () => {
  await scene([], async ({ harness, saved }) => {
    assert.equal(await getConnected(harness.ctx, seeing([])), null)
    assert.equal(harness.stderr(), "Error: No local Unity instances found. Run 'pair' command first.\n")
    assert.equal(harness.ctx.exitCode, 3)
    assert.equal(saved(), null)
  })
})

// NU-190: same discovery outcome, opposite machine truth — a Unity process IS
// live, so the error points at the package install instead of "start the editor"
const UNITY_RUNNING = 'Unity Editor is running, but no UnityUse pipe was found — the UnityUse package is probably '
  + 'not installed in the open project(s). Install the package (docs: '
  + 'https://github.com/Barbarbarbarian/UnityUse#getting-started) and reopen/reload the project.'

test('editor process live, zero pipes: the error points at the package install', async () => {
  await scene([], async ({ harness, saved }) => {
    assert.equal(await getConnected(harness.ctx, seeing([])), null)
    assert.equal(harness.stderr(), `Error: ${UNITY_RUNNING}\n`)
    assert.equal(harness.ctx.exitCode, 3)
    assert.equal(saved(), null)
  }, false, { UNITYUSE_TEST_UNITY_RUNNING: '1' })
})

test('editor process live behind a bypassed pairing: both facts in one error', async () => {
  await scene([], async ({ harness, save, dir }) => {
    save(pairing('unity_use_gonegame_00000000', join(dir, 'gonegame')))
    assert.equal(await getConnected(harness.ctx, seeing([])), null)
    assert.equal(harness.ctx.exitCode, 3)
    const bypass = `saved connection 'unity_use_gonegame_00000000' points at project '${join(dir, 'gonegame')}' which is not live (closed or moved)`
    assert.equal(
      harness.stderr(),
      `(${bypass}; falling back to auto-pairing — run 'pair <project-path-or-pipe-name>' to switch permanently)\n`
        + `Error: ${bypass}; and no other local instance is live. ${UNITY_RUNNING}\n`,
    )
  }, false, { UNITYUSE_TEST_UNITY_RUNNING: '1' })
})

test('no instance at all, behind a bypassed pairing: both facts in one error', async () => {
  await scene([], async ({ harness, save, dir }) => {
    save(pairing('unity_use_gonegame_00000000', join(dir, 'gonegame')))
    assert.equal(await getConnected(harness.ctx, seeing([])), null)
    assert.equal(harness.ctx.exitCode, 3)
    const bypass = `saved connection 'unity_use_gonegame_00000000' points at project '${join(dir, 'gonegame')}' which is not live (closed or moved)`
    assert.equal(
      harness.stderr(),
      `(${bypass}; falling back to auto-pairing — run 'pair <project-path-or-pipe-name>' to switch permanently)\n`
        + `Error: ${bypass}; and no other local instance is live. No local Unity instances found. Run 'pair' command first.\n`,
    )
  })
})

test('a lone remote Player is the only instance: connected over TCP and saved by its endpoint', async () => {
  await scene([PLAYER], async ({ harness, fake, saved }) => {
    const port = fake.ports[0]!
    const connected = await getConnected(harness.ctx, seeing([fake.info(0)]))
    assert.ok(connected !== null)
    assert.equal(connected.autoConnect, false)
    assert.equal(connected.connection.pipeName, null)
    assert.equal(connected.connection.tcpPort, port)
    connected.connection.close()
    assert.equal(harness.stderr(), '')
    assert.ok(harness.stdout().startsWith('[unityuse] connection dir created: '))
    assert.deepEqual(saved(), { name: `127.0.0.1:${port}`, host: '127.0.0.1', port, is_tcp: true, token: null, project_path: join(harness.dir, 'playerbuild') })
  })
})

test('a lone remote Player behind a token: the token cannot be guessed, and the error says where it is', async () => {
  await scene([{ ...PLAYER, token: 'secret' }], async ({ harness, fake, saved }) => {
    const port = fake.ports[0]!
    assert.equal(await getConnected(harness.ctx, seeing([fake.info(0)])), null)
    assert.equal(harness.ctx.exitCode, 3)
    assert.equal(
      harness.stderr(),
      `Error: Connection failed: This Player requires a pairing token (AUTH_REQUIRED). Pair with: pair 127.0.0.1:${port} --token <token>  `
        + "(token was set on the Player's UnityUseRuntimeServer component)\n",
    )
    assert.equal(saved(), null)
  })
})

test('a saved TCP pairing connects through its endpoint and token, without any discovery', async () => {
  await scene([{ ...PLAYER, token: 'secret' }], async ({ harness, fake, save }) => {
    const port = fake.ports[0]!
    save({ name: `127.0.0.1:${port}`, host: '127.0.0.1', port, token: 'secret', project_path: null })
    const connected = await getConnected(harness.ctx, seeing([]))
    assert.ok(connected !== null, 'discovery was blind here, and did not need to see')
    assert.equal(connected.autoConnect, false)
    assert.equal(connected.connection.tcpPort, port)
    assert.equal(connected.result.isEditor, false)
    connected.connection.close()
    assert.equal(harness.stderr(), '')
    assert.deepEqual(fake.requests.map((request) => request.command), ['ping', 'auth', 'ping'])
  })
})

test('a saved TCP pairing that no longer answers: the C# engine doubles the prefix, and so does this one', async () => {
  await scene([], async ({ harness, save }) => {
    const port = await reserveReleasedPort()
    save({ name: `127.0.0.1:${port}`, host: '127.0.0.1', port, token: null, project_path: null })
    assert.equal(await getConnected(harness.ctx, seeing([])), null)
    assert.equal(harness.ctx.exitCode, 3)
    assert.match(harness.stderr(), /^Error: TCP connection failed: TCP connection failed: [^\n]+\n$/)
  })
})

test('an unreadable saved pairing is disclosed, then auto-pairing proceeds', async () => {
  await scene([{ name: 'onlygame' }], async ({ harness, fake, dir }) => {
    mkdirSync(join(dir, '.unityuse'), { recursive: true })
    writeFileSync(connectionPath(harness.ctx), '{"name":"unity_use_x",')
    const connected = await getConnected(harness.ctx, seeing([fake.info(0)]))
    assert.ok(connected !== null)
    connected.connection.close()
    const [unreadable, announced, ...facts] = harness.stderrLines()
    const path = join(dir, '.unityuse', 'connection')
    assert.ok(unreadable!.startsWith(`(saved connection UNREADABLE: .unityuse/connection is not valid JSON (${path}): `), unreadable!)
    assert.ok(unreadable!.endsWith(' — re-pair to rewrite it; falling back to auto-pairing)'), unreadable!)
    // The unreadable pairing has no name left to quote
    assert.equal(announced, `Auto-connecting to: onlygame (${join(dir, 'onlygame')}) — replacing the unavailable saved pairing`)
    assert.deepEqual(facts, CONNECTION_FACTS)
  })
})

test('the paired Editor cuts every handshake: retried while its pipe exists, then reported as not processing', async () => {
  // Real discovery here: the pipe is live, so no scripting is needed and none would help
  await scene([{ name: 'cutgame', respond: { ping: 'close' } }], async ({ harness, fake, save, dir, saved }) => {
    save(pairing(fake.addresses[0]!, join(dir, 'cutgame')))
    assert.equal(await getConnected(harness.ctx, { reconnectWaitMs: 10 }), null)
    assert.equal(harness.ctx.exitCode, 3)
    assert.deepEqual(harness.stderrLines(), [
      '(connection attempt 1 failed during reload window; retrying...)',
      '(connection attempt 2 failed during reload window; retrying...)',
      `Error: Connection failed: ${NOT_PROCESSING}`,
    ])
    assert.deepEqual(saved(), pairing(fake.addresses[0]!, join(dir, 'cutgame')), 'pairing is kept')
  })
})

// ── running a command on the connection ────────────────────────────────────────

test('runWithConnection: the action gets a live connection; a clean run returns with exit code 0', async () => {
  await scene([{ name: 'onlygame' }], async ({ harness, fake }) => {
    await runWithConnection(harness.ctx, async (connection) => {
      const answer = JSON.parse((await connection.sendCommand('ping'))!) as { success: boolean }
      harness.ctx.out(`answered: ${answer.success}`)
    }, seeing([fake.info(0)]))
    assert.equal(harness.ctx.exitCode, 0)
    assert.equal(harness.stdout().endsWith('answered: true\n'), true)
    const [announced, ...facts] = harness.stderrLines()
    assert.equal(announced, `Auto-connecting to: onlygame (${join(harness.dir, 'onlygame')})`)
    assert.deepEqual(facts, CONNECTION_FACTS)
  })
})

test('runWithConnection maps what the exchange threw onto the typed exit codes', async () => {
  const cases = [
    {
      what: 'a command that was sent and not answered in time',
      respond: { cmd: 'hang' },
      code: 5,
      line: /^Error: No response from Unity within 120ms \(request id=[0-9a-f-]{36}, sent at \S+\)\. The command WAS sent/,
    },
    { what: 'a frame that breaks the protocol', respond: { cmd: 'nonsense' }, code: 4, line: /^Error: Unity response is not valid JSON$/ },
  ] as const
  for (const { what, respond, code, line } of cases) {
    await scene([{ name: 'onlygame', respond }], async ({ harness, fake, save, dir }) => {
      save(pairing(fake.addresses[0]!, join(dir, 'onlygame')))
      const ending = await endingOf(
        runWithConnection(harness.ctx, async (connection) => {
          await connection.sendCommand('cmd', null, 120)
        }, { reconnectWaitMs: 10 }),
      )
      assert.equal(ending.code, code, what)
      assert.equal(harness.ctx.exitCode, code, what)
      assert.equal(harness.stderrLines().length, 1, what)
      assert.match(harness.stderrLines()[0]!, line, what)
      assert.equal(harness.stdout(), '', what)
      assert.equal(fake.requests.filter((request) => request.command === 'cmd').length, 1, `${what}: sent exactly once — never re-sent on a lost answer`)
    })
  }
})

test('a transient failure from before the send is retried once, then classified by whether the pipe is still there', async () => {
  const states = [
    [true, 'the pipe is alive but Unity is not processing commands (main loop blocked — likely a modal dialog, synchronous import/long main-thread work, or a suspended editor process)'],
    [false, 'the Unity listener is gone (domain reload in progress, or the project was closed)'],
  ] as const
  for (const [live, state] of states) {
    await scene([{ name: 'onlygame' }], async ({ harness, fake, save, dir }) => {
      save(pairing(fake.addresses[0]!, join(dir, 'onlygame')))
      // The pairing is live, so discovery is real. Only the listing that classifies
      // the exhausted retry is scripted: it is what tells a blocked Editor from a gone one
      let attempts = 0
      const ending = await endingOf(
        runWithConnection(
          harness.ctx,
          async () => {
            attempts++
            throw new TransientConnectionError('boom')
          },
          live ? { transientRetryWaitMs: 10 } : { transientRetryWaitMs: 10, listLocal: () => [] },
        ),
      )
      assert.equal(ending.code, 3)
      assert.equal(attempts, 2, 'one automatic retry is safe: the command definitely did not run')
      assert.deepEqual(harness.stderrLines(), [
        '(transient pipe error: TransientConnectionError; waiting for Unity to recover and retrying once...)',
        `Error: Unity is not responding (TransientConnectionError: boom). Based on pipe state, ${state}.`,
        'Dismiss any modal dialog and check the editor/main-thread state before retrying. Pairing is kept.',
      ])
    })
  }
})

test('runWithConnectionValue: the action’s value, or the fallback when the run was reported a failure', async () => {
  await scene([{ name: 'onlygame', respond: { cmd: 'hang' } }], async ({ harness, fake, save, dir }) => {
    const project = join(dir, 'onlygame')
    save(pairing(fake.addresses[0]!, project))
    assert.equal(await runWithConnectionValue(harness.ctx, async () => 'done', 'not done', seeing([fake.info(0)])), 'done')
    assert.equal(harness.ctx.exitCode, 0)

    const fallback = await runWithConnectionValue(
      harness.ctx,
      async (connection) => {
        await connection.sendCommand('cmd', null, 120)
        return 'done'
      },
      'not done',
      { reconnectWaitMs: 10 },
    )
    assert.equal(fallback, 'not done', 'a reported failure does not end the run: the caller decides')
    assert.equal(harness.ctx.exitCode, 5)
  })
})

test('--json: a failed exchange is the stderr envelope, typed; stdout stays empty', async () => {
  await scene(
    [{ name: 'onlygame', respond: { cmd: 'hang' } }],
    async ({ harness, fake, save, dir }) => {
      save(pairing(fake.addresses[0]!, join(dir, 'onlygame')))
      const ending = await endingOf(
        runWithConnection(harness.ctx, async (connection) => {
          await connection.sendCommand('cmd', null, 120)
        }, seeing([fake.info(0)])),
      )
      assert.equal(ending.code, 5)
      assert.equal(harness.stdout(), '')
      const envelope = JSON.parse(harness.stderr()) as {
        id: unknown
        success: boolean
        _reminder: unknown
        error: { type: string; exit_code: number; retryable: boolean; message: string }
      }
      const { message, ...error } = envelope.error
      assert.deepEqual({ ...envelope, error }, { id: null, success: false, _reminder: null, error: { type: 'timeout', exit_code: 5, retryable: true } })
      assert.match(message, /^No response from Unity within 120ms \(request id=[0-9a-f-]{36}, sent at \S+\)\. The command WAS sent/)
    },
    true,
  )
})
