/** `NetTransport` against real localhost TCP servers (in-process, no Unity).
 *
 * These pin the transport's own behavior, which the client tests on the
 * in-memory fake cannot see: where the wire traces go, and what happens when
 * the peer ends the link at awkward moments. */

import assert from 'node:assert/strict'
import { createServer } from 'node:net'
import type { AddressInfo, Socket } from 'node:net'
import { test } from 'node:test'
import { requestRaw } from '../src/core/client.ts'
import type { ConnectionTarget } from '../src/core/connection.ts'
import { makeRequest, UnityUseError } from '../src/core/envelope.ts'
import { encodeFrame } from '../src/core/protocol.ts'
import { NetTransport } from '../src/node/transport.ts'

/** Start a server on an ephemeral port; `onSocket` owns the connection. */
async function serve(onSocket: (socket: Socket) => void): Promise<{ target: ConnectionTarget; close: () => void }> {
  const server = createServer(onSocket)
  await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve))
  const { port } = server.address() as AddressInfo
  return {
    target: { kind: 'tcp', host: '127.0.0.1', port },
    close: () => {
      server.close()
    },
  }
}

/** Decode the one request frame on `socket`, then hand it to `handle`. */
function onRequest(socket: Socket, handle: (req: { id: string; command: string }) => void): void {
  let buffered = Buffer.alloc(0)
  socket.on('data', (chunk: Buffer) => {
    buffered = Buffer.concat([buffered, chunk])
    if (buffered.byteLength < 4 || buffered.byteLength < 4 + buffered.readInt32LE(0)) return
    handle(JSON.parse(buffered.subarray(4).toString('utf8')))
  })
}

function answer(socket: Socket, id: string, result: unknown): void {
  const body = Buffer.from(JSON.stringify({ id, success: true, result }), 'utf8')
  const frame = Buffer.alloc(4 + body.byteLength)
  frame.writeInt32LE(body.byteLength, 0)
  body.copy(frame, 4)
  socket.write(frame)
}

test('an injected trace sink receives the wire traces of a round trip', async () => {
  const server = await serve((socket) => {
    onRequest(socket, (req) => answer(socket, req.id, { pong: true }))
  })
  const lines: string[] = []
  const transport = new NetTransport({ trace: (line) => lines.push(line) })
  try {
    const req = makeRequest('ping')
    const raw = await requestRaw(transport, server.target, req, { timeoutMs: 5_000 })
    assert.deepEqual(raw.response, { id: req.id, success: true, result: { pong: true } })
    assert.ok(lines.some((line) => line.startsWith('connect tcp 127.0.0.1:') && line.endsWith(' ok')), lines.join('\n'))
    assert.ok(lines.some((line) => line.startsWith('write ') && line.includes('"command":"ping"')), lines.join('\n'))
    assert.ok(lines.includes('close'), lines.join('\n'))
  } finally {
    server.close()
  }
})

test('a server that drops the link without answering fails fast as a connection error', async () => {
  // The end event reaches the transport before the client has started reading.
  const server = await serve((socket) => {
    onRequest(socket, () => socket.end())
  })
  const transport = new NetTransport()
  try {
    const req = makeRequest('ping')
    const started = Date.now()
    await assert.rejects(
      requestRaw(transport, server.target, req, { timeoutMs: 5_000 }),
      (error: unknown) => error instanceof UnityUseError
        && error.type === 'connection'
        && error.message === '[connection] connection closed before ping answered'
        && error.requestId === req.id,
    )
    // Before EOF was remembered this hung until the deadline.
    assert.ok(Date.now() - started < 2_000, 'the failure must come from the EOF, not from the timeout')
  } finally {
    server.close()
  }
})

test('a write on a link the peer already closed rejects at once — it never waits for a drain that cannot come', async () => {
  const server = await serve((socket) => socket.destroy())
  const transport = new NetTransport()
  try {
    await transport.connect(server.target)
    assert.equal(await transport.read(), undefined, 'the peer is gone')
    const started = Date.now()
    await assert.rejects(transport.write(encodeFrame('{"id":"x","command":"ping"}')), /closed/)
    assert.ok(Date.now() - started < 1_000)
  } finally {
    server.close()
  }
})

test('a split response frame is reassembled across reads', async () => {
  const server = await serve((socket) => {
    onRequest(socket, (req) => {
      const body = Buffer.from(JSON.stringify({ id: req.id, success: true, result: { wide: 'x'.repeat(300) } }), 'utf8')
      const frame = Buffer.alloc(4 + body.byteLength)
      frame.writeInt32LE(body.byteLength, 0)
      body.copy(frame, 4)
      // Byte 0 alone, then the rest one byte later: two reads at least.
      socket.write(frame.subarray(0, 1))
      setTimeout(() => socket.write(frame.subarray(1)), 10)
    })
  })
  const transport = new NetTransport()
  try {
    const req = makeRequest('get_object')
    const raw = await requestRaw(transport, server.target, req, { timeoutMs: 5_000 })
    assert.equal(raw.response.success, true)
    assert.equal((raw.response as { result: { wide: string } }).result.wide.length, 300)
  } finally {
    server.close()
  }
})
