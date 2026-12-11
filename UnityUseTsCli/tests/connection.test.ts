/** One instance connection and the wire exchange (UnityUseCore's ConnectionManager):
 * what a connect reports for every way Unity can answer — or fail to — and what
 * a send turns each failure into. The error kinds are what the retry policy and
 * the `error.type` of a `--json` envelope are decided on, so they are pinned
 * with their full texts. Scripted instances only; nothing touches a real Editor
 * and nothing is broadcast. */

import assert from 'node:assert/strict'
import { createHash, randomBytes } from 'node:crypto'
import { join } from 'node:path'
import { createServer, type Server, type Socket } from 'node:net'
import { tmpdir } from 'node:os'
import { test } from 'node:test'
import { parseBeacon } from '../src/connection/beacon.ts'
import { ProtocolError, ResponseTimeoutError } from '../src/connection/errors.ts'
import { computeProof, connectPipe, connectTcp, hashToken, scanPipes, scanPipesEnriched } from '../src/connection/manager.ts'
import type { RunContext } from '../src/context.ts'
import { okFrame, startFakeUnity } from './fake-unity.ts'
import type { FakeInstance, FakeUnity } from './fake-unity.ts'
import { escapeRegExp, makeHarness, reserveReleasedPort } from './helpers.ts'
import type { Harness } from './helpers.ts'

const NOT_PROCESSING =
  'Unity is not processing commands: the pipe is alive and accepts connections, but the editor main loop is not pumping '
  + '(modal dialog? synchronous import or long-running main-thread work? process suspended?). Dismiss any modal dialog '
  + 'and check the editor/main-thread state, then retry.'
const STAMP_SHAPE = String.raw`\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{7}[+-]\d{2}:\d{2}`
const ID_SHAPE = String.raw`[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}`

interface Rig {
  readonly harness: Harness
  readonly ctx: RunContext
  readonly fake: FakeUnity
}

async function withFake<T>(instances: readonly FakeInstance[], run: (rig: Rig) => Promise<T>): Promise<T> {
  const harness = await makeHarness()
  const fake = await startFakeUnity(instances, harness.dir)
  try {
    return await run({ harness, ctx: harness.ctx, fake })
  } finally {
    await fake.close()
    harness.close()
  }
}

const commandsOf = (fake: FakeUnity): string[] => fake.requests.map((request) => request.command)

/** What `connectPipe` reports for a protocol failure during the handshake. */
function pipeFailure(pipeName: string, message: string | RegExp): RegExp {
  return new RegExp(`^${escapeRegExp(`Connection failed (pipe \\\\.\\pipe\\${pipeName}): `)}${typeof message === 'string' ? escapeRegExp(message) : message.source}$`)
}

// ── connect: a local Editor ────────────────────────────────────────────────────

test('connectPipe: connect + ping, then the connection carries commands', async () => {
  await withFake([{ name: 'livegame' }], async ({ ctx, fake, harness }) => {
    const outcome = await connectPipe(ctx, fake.addresses[0]!)
    assert.equal(outcome.result.success, true)
    assert.equal(outcome.result.projectName, 'livegame', 'the base name behind the pipe name')
    assert.equal(outcome.result.projectPath, join(harness.dir, 'livegame'))
    assert.equal(outcome.result.unityVersion, '2022.3.62f3c1')
    assert.equal(outcome.result.isEditor, true)
    assert.equal(outcome.connection?.pipeName, fake.addresses[0])

    const frame = JSON.parse((await outcome.connection!.sendCommand('ping'))!) as { id: string; success: boolean }
    assert.equal(frame.success, true)
    assert.equal(frame.id, fake.requests[1]!.id, 'the answer is matched to the request it answers')
    assert.equal(fake.requests[1]!.params, null, 'a command without parameters carries parameters_json: null')
    outcome.connection!.close()
    assert.deepEqual(harness.stderrLines(), [], 'a clean connect is silent')

    const prefixed = await connectPipe(ctx, `\\\\.\\pipe\\${fake.addresses[0]!}`)
    assert.equal(prefixed.result.success, true, 'a \\\\.\\pipe\\ prefix is tolerated')
    prefixed.connection!.close()
  })
})

test('connectPipe: a pipe that is not there is reported at the end of the connect budget, as a cancellation', async () => {
  await withFake([], async ({ ctx }) => {
    const started = Date.now()
    const outcome = await connectPipe(ctx, 'unity_use_missing_deadbeef', false, 300)
    assert.equal(outcome.result.success, false)
    assert.equal(outcome.result.error, 'Connection failed (pipe \\\\.\\pipe\\unity_use_missing_deadbeef): The operation was canceled.')
    assert.equal(outcome.connection, null, 'a failed connect leaves nothing open')
    assert.ok(Date.now() - started >= 250, 'the budget is waited out: the Editor may be recreating its pipe')
  })
})

test('connectPipe: a pipe that accepts the connection and never answers is "not processing commands"', async () => {
  await withFake([{ name: 'silentgame', silent: true }], async ({ ctx, fake, harness }) => {
    const outcome = await connectPipe(ctx, fake.addresses[0]!)
    assert.equal(outcome.result.success, false)
    assert.equal(outcome.result.error, NOT_PROCESSING)
    assert.equal(outcome.connection, null)
    // Loud on stderr, with the detail in the log file — never on stdout
    assert.deepEqual(harness.stderrLines(), ['[UnityUse] ERROR: The ping was not answered within 3000ms'])
    assert.equal(harness.stdout(), '')
    assert.match(harness.fileLog(), /\[ERROR\] The ping was not answered within 3000ms\nStackTrace:\n/)
  })
})

test('connectPipe: a handshake cut short (the peer closes) reads as "not processing commands", quietly', async () => {
  await withFake([{ name: 'cutgame', respond: { ping: 'close' } }], async ({ ctx, fake, harness }) => {
    const outcome = await connectPipe(ctx, fake.addresses[0]!)
    assert.equal(outcome.result.error, NOT_PROCESSING)
    assert.equal(outcome.connection, null)
    assert.deepEqual(harness.stderrLines(), [], 'an EOF is an answer of sorts: nothing is logged')
  })
})

test('connectPipe: a ping that reports success:false is no answer', async () => {
  await withFake([{ name: 'busygame', respond: { ping: '{"id":"<ID>","success":false,"error":{"message":"reloading"}}' } }], async ({ ctx, fake }) => {
    const outcome = await connectPipe(ctx, fake.addresses[0]!)
    assert.equal(outcome.result.error, NOT_PROCESSING)
  })
})

test('connectPipe: everything else the ping can say that is not an answer is a protocol failure naming the pipe', async () => {
  const cases: readonly [what: string, response: string, message: string | RegExp][] = [
    ['a body that is not JSON', 'not json at all', 'Unity response is not valid JSON'],
    ['a success envelope without a result', '{"id":"<ID>","success":true}', 'Malformed ping response: successful envelope has no result'],
    ['a result that is not an object', okFrame([1, 2]), 'Malformed ping response: result is not an object'],
    ['a field of the wrong type', okFrame({ status: 'ok', is_playing: 'yes' }), 'Malformed ping response: field "is_playing" must be a boolean'],
    ['an envelope without success', '{"id":"<ID>"}', 'Unity response envelope is missing a boolean success field'],
    ['an envelope without an id', '{"success":true}', 'Unity response envelope is missing a string id'],
    ['a frame that is not an object', '[1,2]', 'Unity response envelope must be a JSON object'],
    [
      "someone else's answer",
      '{"id":"other","success":true,"result":{"status":"ok"}}',
      new RegExp(`${escapeRegExp("Unity response id mismatch: expected '")}${ID_SHAPE}${escapeRegExp("', received 'other'. The response belongs to a different request and will not be delivered.")}`),
    ],
    [
      'a result whose status is not "ok"',
      okFrame({ status: 'busy', is_playing: true }),
      new RegExp(`${escapeRegExp("Ping response id '")}${ID_SHAPE}${escapeRegExp("' carried a non-ping result (status 'busy')")}`),
    ],
  ]
  for (const [what, response, message] of cases) {
    await withFake([{ name: 'oddone', respond: { ping: response } }], async ({ ctx, fake }) => {
      const outcome = await connectPipe(ctx, fake.addresses[0]!)
      assert.equal(outcome.result.success, false, what)
      assert.match(outcome.result.error!, pipeFailure(fake.addresses[0]!, message), what)
      assert.equal(outcome.connection, null, what)
    })
  }
})

test("connectPipe with addons: the list is read into UnityUseCore's AddonInfo shape, strictly", async () => {
  const addons = [
    { name: 'build-scene', path: 'Assets/Addons/build-scene.ucmd', description: 'Builds the garden', category: 'Scene', parameters: [{ name: 'level', type: 'int', default_value: '3' }] },
    { description: null },
  ]
  await withFake([{ name: 'addonsgame', addons }], async ({ ctx, fake }) => {
    const plain = await connectPipe(ctx, fake.addresses[0]!)
    assert.equal(plain.result.addons, null, 'the addon list is requested, not volunteered')
    assert.equal(fake.requests.at(-1)!.params, null)
    plain.connection!.close()

    const withList = await connectPipe(ctx, fake.addresses[0]!, true)
    assert.deepEqual(fake.requests.at(-1)!.params, { include_addons: true })
    assert.deepEqual(withList.result.addons, [
      {
        path: 'Assets/Addons/build-scene.ucmd',
        name: 'build-scene',
        description: 'Builds the garden',
        category: 'Scene',
        parameters: [{ name: 'level', type: 'int', defaultValue: '3', description: null }],
      },
      { path: '', name: '', description: null, category: null, parameters: null },
    ])
    withList.connection!.close()
  })

  const malformed: readonly [result: unknown, expected: string][] = [
    [{ addons: 'none' }, 'Malformed ping response: field "addons" must be an array'],
    [{ addons: [1] }, 'Malformed ping response: field "addons" must be an object'],
    [{ addons: [{ description: 3 }] }, 'Malformed ping response: field "addons.description" must be a string'],
    [{ addons: [{ parameters: 'x' }] }, 'Malformed ping response: field "addons.parameters" must be an array'],
    [{ addons: [{ parameters: [{ default_value: {} }] }] }, 'Malformed ping response: field "addons.parameters[0].default_value" must be a string'],
  ]
  for (const [result, expected] of malformed) {
    await withFake([{ name: 'badgame', respond: { ping: okFrame({ status: 'ok', ...(result as object) }) } }], async ({ ctx, fake }) => {
      const outcome = await connectPipe(ctx, fake.addresses[0]!)
      assert.equal(outcome.result.error, `Connection failed (pipe \\\\.\\pipe\\${fake.addresses[0]}): ${expected}`)
    })
  }
})

// ── connect: a remote Player over TCP ──────────────────────────────────────────

const PLAYER: FakeInstance = { name: 'playerbuild', tcp: true, ping: { is_editor: false, editor_interaction_mode: null, package_is_link: null, package_path: null } }
const LOCKED: FakeInstance = { ...PLAYER, token: 'secret' }

test('connectTcp: the Player answers, and is known by its endpoint', async () => {
  await withFake([PLAYER], async ({ ctx, fake }) => {
    const port = fake.ports[0]!
    const outcome = await connectTcp(ctx, '127.0.0.1', port)
    assert.equal(outcome.result.success, true, outcome.result.error!)
    assert.equal(outcome.result.projectName, `127.0.0.1:${port}`)
    assert.equal(outcome.result.isEditor, false)
    assert.equal(outcome.connection?.pipeName, null)
    assert.equal(outcome.connection?.tcpHost, '127.0.0.1')
    assert.equal(outcome.connection?.tcpPort, port)
    assert.deepEqual(commandsOf(fake), ['ping'])
    outcome.connection!.close()
  })
})

test('connectTcp: nothing listening is a TCP connection failure', async () => {
  await withFake([], async ({ ctx }) => {
    const outcome = await connectTcp(ctx, '127.0.0.1', await reserveReleasedPort())
    assert.equal(outcome.result.success, false)
    assert.match(outcome.result.error!, /^TCP connection failed: /)
    assert.equal(outcome.connection, null)
  })
})

test('connectTcp: the pairing token gate — missing, wrong, right', async () => {
  const missing = await withFake([LOCKED], async ({ ctx, fake }) => {
    const port = fake.ports[0]!
    const outcome = await connectTcp(ctx, '127.0.0.1', port, true)
    return { error: outcome.result.error, connection: outcome.connection, port, commands: commandsOf(fake) }
  })
  assert.equal(missing.connection, null)
  assert.equal(
    missing.error,
    `This Player requires a pairing token (AUTH_REQUIRED). Pair with: pair 127.0.0.1:${missing.port} --token <token>  `
      + "(token was set on the Player's UnityUseRuntimeServer component)",
  )
  assert.deepEqual(missing.commands, ['ping'], 'a Player that will not talk is asked nothing more')

  const wrong = await withFake([LOCKED], async ({ ctx, fake }) => ({
    error: (await connectTcp(ctx, '127.0.0.1', fake.ports[0]!, true, 'nope')).result.error,
    commands: commandsOf(fake),
  }))
  assert.equal(
    wrong.error,
    "Pairing rejected (AUTH_FAILED): wrong token for this Player. Re-pair with the token set on the Player's UnityUseRuntimeServer component.",
  )
  assert.deepEqual(wrong.commands, ['ping', 'auth'])

  await withFake([LOCKED], async ({ ctx, fake }) => {
    const outcome = await connectTcp(ctx, '127.0.0.1', fake.ports[0]!, true, 'secret')
    assert.equal(outcome.result.success, true, outcome.result.error!)
    assert.deepEqual(commandsOf(fake), ['ping', 'auth', 'ping'], 'the challenge, the answer, then the ping again under a fresh id')
    assert.deepEqual(fake.requests[0]!.params, { include_addons: true })
    assert.deepEqual(fake.requests[2]!.params, { include_addons: true }, 'the repeated ping keeps its parameters')
    assert.match((fake.requests[1]!.params as { proof: string }).proof, /^[0-9a-f]{64}$/, 'the proof is the hash, never the token')
    assert.notEqual(fake.requests[1]!.params && JSON.stringify(fake.requests[1]!.params).includes('secret'), true, 'the token itself never goes on the wire')
    assert.notEqual(new Set([fake.requests[0]!.id, fake.requests[2]!.id]).size, 1, 'the repeated ping runs under a fresh id')
    outcome.connection!.close()
  })
})

test('the pairing proof: sha256(pairingHashHex + nonce), pairingHashHex = sha256(token), lower-case hex', () => {
  const sha256Hex = (text: string): string => createHash('sha256').update(text, 'utf-8').digest('hex')
  const token = 'pässwörd-秘密'
  const nonce = randomBytes(16).toString('hex')
  assert.equal(hashToken(token), sha256Hex(token))
  assert.equal(computeProof(hashToken(token), nonce), sha256Hex(`${sha256Hex(token)}${nonce}`))
})

test('connectTcp: a Player that accepts the connection and stays silent fails at the ping deadline', async () => {
  await withFake([{ ...PLAYER, silent: true }], async ({ ctx, fake }) => {
    const outcome = await connectTcp(ctx, '127.0.0.1', fake.ports[0]!)
    assert.equal(outcome.result.success, false)
    assert.equal(outcome.result.error, 'TCP connection failed: The operation was canceled.')
  })
})

// ── sending a command ──────────────────────────────────────────────────────────

test('sendCommand: no answer in time is a timeout that says the command WAS sent', async () => {
  await withFake([{ name: 'slowgame', respond: { slow: 'hang' } }], async ({ ctx, fake }) => {
    const { connection } = await connectPipe(ctx, fake.addresses[0]!)
    let caught: unknown
    try {
      await connection!.sendCommand('slow', { a: 1 }, 150)
    } catch (error) {
      caught = error
    }
    assert.ok(caught instanceof ResponseTimeoutError, `a ResponseTimeoutError, got ${String(caught)}`)
    const message = (caught as Error).message
    assert.match(
      message,
      new RegExp(
        `^No response from Unity within 150ms \\(request id=(${ID_SHAPE}), sent at (${STAMP_SHAPE})\\)\\. `
          + 'The command WAS sent and may already have been \\(or still be\\) executed on the Unity side — do NOT blindly '
          + 'retry side-effecting commands. When it finishes, Unity logs the dead response with this request id; await it '
          + `with await_log --filter "\\1" --since "\\2", or verify the outcome with get_logs --since "\\2" / re-reading the scene state\\.$`,
      ),
    )
    const sent = fake.requests.at(-1)!
    assert.equal(sent.command, 'slow')
    assert.deepEqual(sent.params, { a: 1 })
    assert.equal(/request id=([0-9a-f-]{36})/.exec(message)![1], sent.id, 'the id in the message is the id that went on the wire')
    // sentAt is the engine's clock handle for get_logs / await_log: local time, 7 fractional digits, an explicit offset
    const sentAt = /sent at (\S+?)\)\./.exec(message)![1]!
    assert.ok(Math.abs(Date.parse(sentAt) - Date.now()) < 60_000, `sent at ${sentAt} reads as a moment ago`)
    connection!.close()
  })
})

test('sendCommand: the peer closing without an answer is a null response', async () => {
  await withFake([{ name: 'cutgame2', respond: { cut: 'close' } }], async ({ ctx, fake }) => {
    const { connection } = await connectPipe(ctx, fake.addresses[0]!)
    assert.equal(await connection!.sendCommand('cut'), null)
    connection!.close()
  })
})

test('sendCommand: a frame that breaks the envelope contract is a protocol error', async () => {
  const cases: readonly [what: string, response: string, message: string | RegExp][] = [
    ['not JSON', 'nonsense', 'Unity response is not valid JSON'],
    ['not an object', '"text"', 'Unity response envelope must be a JSON object'],
    ['no id', '{"success":true}', 'Unity response envelope is missing a string id'],
    ['no success', '{"id":"<ID>"}', 'Unity response envelope is missing a boolean success field'],
    [
      "someone else's answer",
      '{"id":"other","success":true}',
      new RegExp(`${escapeRegExp("Unity response id mismatch: expected '")}${ID_SHAPE}${escapeRegExp("', received 'other'. The response belongs to a different request and will not be delivered.")}`),
    ],
  ]
  for (const [what, response, message] of cases) {
    await withFake([{ name: 'protocolgame', respond: { cmd: response } }], async ({ ctx, fake }) => {
      const { connection } = await connectPipe(ctx, fake.addresses[0]!)
      await assert.rejects(
        connection!.sendCommand('cmd'),
        (error: unknown) => error instanceof ProtocolError && new RegExp(`^${typeof message === 'string' ? escapeRegExp(message) : message.source}$`).test(error.message),
        what,
      )
      connection!.close()
    })
  }
})

test("sendCommand: Unity's legacy id-less {\"Error\"} frame passes as it is", async () => {
  const legacy = '{"Error":"Unknown command: nope","protocol_version":1}'
  await withFake([{ name: 'legacygame', respond: { nope: legacy } }], async ({ ctx, fake }) => {
    const { connection } = await connectPipe(ctx, fake.addresses[0]!)
    assert.equal(await connection!.sendCommand('nope'), legacy)
    connection!.close()
  })
})

test('sendCommand: an oversized request is refused here, before it can confuse the server', async () => {
  await withFake([{ name: 'biggame' }], async ({ ctx, fake }) => {
    const { connection } = await connectPipe(ctx, fake.addresses[0]!)
    const before = fake.requests.length
    // A string parameter is taken for JSON as it is. The body is the request JSON
    // around it: a parameter text of exactly the limit pushes it over
    await assert.rejects(
      connection!.sendCommand('x', JSON.stringify('a'.repeat(256 * 1024))),
      (error: unknown) => error instanceof ProtocolError && error.message === 'Request too large (256KB > 256KB limit)',
    )
    assert.equal(fake.requests.length, before, 'nothing went on the wire')
    // One that fits is delivered
    const fitted = 'a'.repeat(256 * 1024 - 300)
    assert.equal(typeof (await connection!.sendCommand('x', JSON.stringify(fitted))), 'string')
    assert.equal(fake.requests.at(-1)!.params, fitted)
    connection!.close()
  })
})

// ── a lost framing ─────────────────────────────────────────────────────────────

/** A peer that writes raw bytes, to say things no scripted frame can. */
async function withRawPeer(say: (socket: Socket) => void, run: (pipeName: string, ctx: RunContext) => Promise<void>): Promise<void> {
  const harness = await makeHarness()
  const pipeName = `unity_use_rawgame_${randomBytes(4).toString('hex')}`
  const sockets: Socket[] = []
  const server: Server = createServer((socket) => {
    sockets.push(socket)
    socket.on('error', () => {})
    socket.once('data', () => say(socket))
  })
  const path = process.platform === 'win32' ? `\\\\.\\pipe\\${pipeName}` : join(tmpdir(), `CoreFxPipe_${pipeName}`)
  await new Promise<void>((resolve) => server.listen(path, resolve))
  try {
    await run(pipeName, harness.ctx)
  } finally {
    for (const socket of sockets) socket.destroy()
    await new Promise<void>((resolve) => server.close(() => resolve()))
    harness.close()
  }
}

test('a length prefix that is negative or over the limit means the framing is lost: refused, never resynchronized', async () => {
  await withRawPeer((socket) => socket.write(Buffer.from([-1, -1, -1, -1])), async (pipeName, ctx) => {
    const outcome = await connectPipe(ctx, pipeName)
    assert.equal(outcome.result.error, `Connection failed (pipe \\\\.\\pipe\\${pipeName}): Invalid message length: -1`)
  })
  await withRawPeer((socket) => socket.write(Buffer.from([0, 0, 8, 0, 1, 2, 3])), async (pipeName, ctx) => {
    const outcome = await connectPipe(ctx, pipeName)
    assert.equal(outcome.result.error, `Connection failed (pipe \\\\.\\pipe\\${pipeName}): Response too large (512KB > 256KB limit)`)
  })
  // Unframed text: its first four bytes read as a huge length
  await withRawPeer((socket) => socket.write('not json at all'), async (pipeName, ctx) => {
    const outcome = await connectPipe(ctx, pipeName)
    assert.match(outcome.result.error!, /^Connection failed \(pipe .*?\): Response too large \(\d+KB > 256KB limit\)$/)
  })
})

// ── scanning ───────────────────────────────────────────────────────────────────

test('scanPipes: every local pipe whose name contains the query, case-insensitively, probed by nobody', async () => {
  await withFake([{ name: 'zzqalpha' }, { name: 'zzqbeta' }, { name: 'zzrunrelated' }], async ({ ctx, fake }) => {
    const names = (query: string): string[] => scanPipes(ctx, query).map((pipe) => pipe.name)
    assert.deepEqual(names('zzq').sort(), [fake.addresses[0], fake.addresses[1]].sort())
    assert.deepEqual(names('ZZQBETA'), [fake.addresses[1]])
    assert.ok(scanPipes(ctx, null).some((pipe) => pipe.name === fake.addresses[2]))
    assert.equal(scanPipes(ctx, 'zzq')[0]!.projectPath, null, 'a plain listing probes nothing')
    assert.equal(scanPipes(ctx, 'zzq')[0]!.projectName, 'zzqalpha')
    assert.deepEqual(fake.requests, [])
  })
})

test('scanPipesEnriched: each instance probed on its own connection; a silent one stays, marked', async () => {
  await withFake([{ name: 'zzqalive' }, { name: 'zzqsilent', silent: true }], async ({ ctx, fake, harness }) => {
    const enriched = await scanPipesEnriched(ctx, 'zzq', false)
    assert.equal(enriched.length, 2)
    const alive = enriched.find((pipe) => pipe.name === fake.addresses[0])!
    assert.equal(alive.responding, true)
    assert.equal(alive.projectPath, join(harness.dir, 'zzqalive'))
    assert.equal(alive.unityVersion, '2022.3.62f3c1')
    assert.equal(alive.isEditor, true)
    const silent = enriched.find((pipe) => pipe.name === fake.addresses[1])!
    assert.equal(silent.responding, false)
    assert.equal(silent.projectPath, null, 'nothing is known about it beyond its name')
    assert.deepEqual(fake.requests.map((request) => request.instance).sort(), ['zzqalive', 'zzqsilent'], 'each was asked once, with a bare ping')
    assert.deepEqual(harness.stderrLines(), [], 'a probe that gets no answer is a fact, not an error')
  })
})

// ── the LAN beacon ─────────────────────────────────────────────────────────────

// The real probe is a LAN broadcast; it is never fired from a test. Its parser is pure.

test('parseBeacon: host and port make an instance; the rest is optional', () => {
  assert.deepEqual(parseBeacon('{"name":"unity_use_runtime_myapp","host":"192.168.1.50","port":62211,"product":"MyApp","version":2}'), {
    name: 'unity_use_runtime_myapp',
    projectName: 'MyApp',
    host: '192.168.1.50',
    port: 62211,
    version: 2,
    projectPath: null,
    unityVersion: null,
    isEditor: null,
    responding: null,
  })
  // Case-insensitive keys, quoted or bare numbers; a missing version slot reads as 1
  assert.equal(parseBeacon('{"PORT":"62211","Host":"h"}')?.port, 62211)
  assert.equal(parseBeacon('{"host":"h","port":62211}')?.version, 1)
  assert.equal(parseBeacon('{"host":"h","port":62211}')?.name, 'unknown')
  assert.equal(parseBeacon('{"host":"h","port":62211}')?.projectName, 'unknown')
  assert.equal(parseBeacon('{"host":"h","port":62211,"name":"n"}')?.projectName, 'n', 'no product: the name stands in')
  // Not an instance
  assert.equal(parseBeacon('{"name":"x"}'), null, 'no host')
  assert.equal(parseBeacon('{"host":"","port":1}'), null, 'an empty host')
  assert.equal(parseBeacon('{"host":"h"}'), null, 'no port')
  assert.equal(parseBeacon('{"host":"h","port":0}')?.port, 0, 'any int parses as a port, 0 included — as loose as the C# hand parser')
  assert.equal(parseBeacon('{"host":"h","port":"x"}'), null, 'a port that is not a number')
  assert.equal(parseBeacon('{"host":"h","port":99999999999}'), null, 'out of int32')
  assert.equal(parseBeacon('{"host":"h","port": 62211}'), null, 'a space after the colon stops the hand parser')
  assert.equal(parseBeacon('not json'), null)
})
