/** Frame codec contract tests — the negative cases mirror C# `PipeProtocol` semantics. */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { encodeFrame, FrameReader, MAX_MESSAGE_SIZE, ProtocolError } from '../../src/core/protocol.ts'

test('encodeFrame prefixes an Int32 LE length', () => {
  const body = JSON.stringify({ id: '1', command: 'ping' })
  const frame = encodeFrame(body)
  assert.equal(frame.byteLength, 4 + Buffer.byteLength(body))
  assert.equal(new DataView(frame.buffer).getInt32(0, true), Buffer.byteLength(body))
  assert.equal(Buffer.from(frame.subarray(4)).toString('utf-8'), body)
})

test('encodeFrame rejects oversized bodies locally', () => {
  assert.throws(() => encodeFrame('x'.repeat(MAX_MESSAGE_SIZE + 1)), ProtocolError)
})

test('FrameReader reassembles a message delivered byte-by-byte', () => {
  const reader = new FrameReader()
  const frame = Buffer.from(encodeFrame('{"a":1}'))
  let out: string[] = []
  for (const byte of frame) {
    out = out.concat(reader.push(new Uint8Array([byte])))
  }
  assert.deepEqual(out, ['{"a":1}'])
})

test('FrameReader emits multiple frames in one chunk and keeps residue', () => {
  const reader = new FrameReader()
  const first = Buffer.from(encodeFrame('"one"'))
  const second = Buffer.from(encodeFrame('"two"'))
  const partial = second.subarray(0, 3) // trailing residue must wait for more bytes
  assert.deepEqual(reader.push(new Uint8Array(Buffer.concat([first, partial]))), ['"one"'])
  assert.deepEqual(reader.push(new Uint8Array(second.subarray(3))), ['"two"'])
})

test('FrameReader throws on negative length (lost framing → drop connection)', () => {
  const reader = new FrameReader()
  const garbage = new Uint8Array(4)
  new DataView(garbage.buffer).setInt32(0, -1, true)
  assert.throws(() => reader.push(garbage), ProtocolError)
})

test('FrameReader throws on over-limit length', () => {
  const reader = new FrameReader()
  const garbage = new Uint8Array(4)
  new DataView(garbage.buffer).setInt32(0, MAX_MESSAGE_SIZE + 1, true)
  assert.throws(() => reader.push(garbage), ProtocolError)
})
