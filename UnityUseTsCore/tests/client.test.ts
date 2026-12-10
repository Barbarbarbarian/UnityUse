/** Client contract tests on an in-memory transport.
 *
 * The stateless helpers and the multi-request session share one exchange, so
 * both are pinned here: verbatim frame passthrough, legacy frames, id matching,
 * the single deadline of a stateless request, and what a timeout leaves behind. */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { encodeFrame } from '../src/core/protocol.ts'
import { openSession, requestCommand, requestRaw } from '../src/core/client.ts'
import type { Transport } from '../src/core/client.ts'
import type { ConnectionTarget } from '../src/core/connection.ts'
import { makeRequest, makeRequestWith, UnityUseError } from '../src/core/envelope.ts'
import type { CommandRequest } from '../src/core/envelope.ts'

const TARGET: ConnectionTarget = { kind: 'tcp', host: '127.0.0.1', port: 62211 }

/** What the fake server answers for the n-th request; undefined = silence. */
type Responder = (req: CommandRequest, index: number) => string | undefined

const echo: Responder = (req) => JSON.stringify({ id: req.id, success: true, result: { echo: req.command } })

class FakeTransport implements Transport {
  connects = 0
  closes = 0
  requests: CommandRequest[] = []
  private closed = false
  private readonly chunks: Uint8Array[] = []
  private waiter: ((chunk: Uint8Array | undefined) => void) | undefined
  private readonly respond: Responder

  constructor(respond: Responder) {
    this.respond = respond
  }

  async connect(): Promise<void> {
    this.connects++
  }

  async write(bytes: Uint8Array): Promise<void> {
    const req = JSON.parse(new TextDecoder().decode(bytes.subarray(4))) as CommandRequest
    this.requests.push(req)
    const json = this.respond(req, this.requests.length - 1)
    if (json !== undefined) this.deliver(encodeFrame(json))
  }

  read(): Promise<Uint8Array | undefined> {
    const chunk = this.chunks.shift()
    if (chunk !== undefined) return Promise.resolve(chunk)
    // Like the real transport: a closed link answers "closed" instead of waiting.
    if (this.closed) return Promise.resolve(undefined)
    return new Promise((resolve) => {
      this.waiter = resolve
    })
  }

  close(): void {
    this.closes++
    this.closed = true
    const waiting = this.waiter
    this.waiter = undefined
    waiting?.(undefined)
  }

  private deliver(chunk: Uint8Array): void {
    const waiting = this.waiter
    if (waiting !== undefined) {
      this.waiter = undefined
      waiting(chunk)
    } else {
      this.chunks.push(chunk)
    }
  }
}

const isUnityError = (type: string, check: (error: UnityUseError) => boolean = () => true) =>
  (error: unknown): boolean => error instanceof UnityUseError && error.type === type && check(error)

test('requestRaw hands back the frame verbatim, with the request stamps', async () => {
  // Key order and the double space must survive: a CLI echoes this text byte for byte.
  const transport = new FakeTransport((req) => `{"id":"${req.id}","success":true,  "result":{"n":1}}`)
  const req = makeRequestWith('get_logs', { count: 5 })
  const raw = await requestRaw(transport, TARGET, req)

  assert.equal(raw.json, `{"id":"${req.id}","success":true,  "result":{"n":1}}`)
  assert.equal(raw.request, req)
  assert.deepEqual(raw.response, { id: req.id, success: true, result: { n: 1 } })
  assert.match(raw.sentAt, /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{7}[+-]\d{2}:\d{2}$/)
  // One command per connection.
  assert.equal(transport.connects, 1)
  assert.deepEqual(transport.requests, [req])
  assert.ok(transport.closes >= 1, 'the connection is torn down')
})

test('a legacy {"Error": "..."} frame keeps its text and synthesizes a failure envelope', async () => {
  const transport = new FakeTransport(() => '{"Error":"Unknown command: nope"}')
  const req = makeRequest('nope')
  const raw = await requestRaw(transport, TARGET, req)
  assert.equal(raw.json, '{"Error":"Unknown command: nope"}')
  assert.deepEqual(raw.response, { id: req.id, success: false, error: { code: 'HANDLER_ERROR', message: 'Unknown command: nope' } })
})

test('openSession answers several requests on one connection', async () => {
  const transport = new FakeTransport(echo)
  const session = await openSession(transport, TARGET)
  const first = await session.send(makeRequest('ping'))
  const second = await session.send(makeRequest('status'))

  assert.equal(transport.connects, 1)
  assert.equal(first.request.command, 'ping')
  assert.equal(second.request.command, 'status')
  assert.equal(second.response.success, true)

  session.close()
  session.close() // idempotent
  assert.equal(transport.closes, 1)
})

test('a timed-out send closes the session — a late frame can never pass for the next answer', async () => {
  let answering = false
  const transport = new FakeTransport((req) => (answering ? echo(req, 0) : undefined))
  const session = await openSession(transport, TARGET)
  const doomed = makeRequest('ping')

  await assert.rejects(
    session.send(doomed, { timeoutMs: 20 }),
    isUnityError('timeout', (error) => error.requestId === doomed.id && error.sentAt !== undefined),
  )
  assert.equal(transport.closes, 1, 'the connection is torn down with the session')

  // The late answer, were it to arrive now, has nowhere to go.
  answering = true
  await assert.rejects(session.send(makeRequest('status')), isUnityError('connection'))
  assert.deepEqual(transport.requests, [doomed], 'the second request never reached the wire')
})

test('a stateless request covers connect + round trip with one deadline, then closes the transport', async () => {
  const transport = new FakeTransport(() => undefined)
  const req = makeRequest('ping')
  await assert.rejects(
    requestRaw(transport, TARGET, req, { timeoutMs: 20 }),
    isUnityError('timeout', (error) => error.message === '[timeout] ping timed out after 20ms' && error.requestId === req.id),
  )
  // The read would otherwise stay pending until the peer closes or the process exits.
  assert.ok(transport.closes >= 1, 'a lost race must not leave the connection open')
})

test('an abort signal cancels the exchange as a cli error', async () => {
  const transport = new FakeTransport(() => undefined)
  const controller = new AbortController()
  const pending = requestRaw(transport, TARGET, makeRequest('ping'), { signal: controller.signal })
  setTimeout(() => controller.abort(), 10)
  await assert.rejects(pending, isUnityError('cli', (error) => error.message === '[cli] ping cancelled'))
})

test('a response for another request is a protocol error', async () => {
  const transport = new FakeTransport(() => JSON.stringify({ id: 'someone-else', success: true, result: {} }))
  await assert.rejects(
    requestCommand(transport, TARGET, 'ping'),
    isUnityError('protocol', (error) => /response id someone-else does not match request/.test(error.message)),
  )
})

test('a frame that is neither an envelope nor a legacy error is a protocol error', async () => {
  const transport = new FakeTransport(() => '{"success":"yes"}')
  await assert.rejects(
    requestCommand(transport, TARGET, 'ping'),
    isUnityError('protocol', (error) => /unparseable frame from Unity/.test(error.message)),
  )
})

test('the peer closing before an answer is a connection error that quotes the request id', async () => {
  const transport = new FakeTransport(() => undefined)
  // Simulate the server dropping the link right after reading the request.
  const originalWrite = transport.write.bind(transport)
  transport.write = async (bytes) => {
    await originalWrite(bytes)
    transport.close()
  }
  await assert.rejects(
    requestCommand(transport, TARGET, 'ping'),
    isUnityError('connection', (error) => error.message === '[connection] connection closed before ping answered' && error.requestId !== undefined),
  )
})

test('a connect failure is a connection error naming the target', async () => {
  const transport = new FakeTransport(echo)
  transport.connect = async () => {
    throw new Error('ENOENT')
  }
  await assert.rejects(
    requestCommand(transport, TARGET, 'ping'),
    isUnityError('connection', (error) => error.message === '[connection] cannot connect tcp 127.0.0.1:62211: ENOENT'),
  )
  assert.deepEqual(transport.requests, [], 'nothing is sent when the connect fails')
})
