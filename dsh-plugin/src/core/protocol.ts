/** Frame codec for the UnityUse wire protocol.
 *
 * Wire format: 4-byte Int32 LE length prefix + UTF-8 JSON, mirrored from
 * UnityUseCore `PipeProtocol` (MaxMessageSize = 256 KB; a length that is
 * negative or over the limit means the stream has lost framing — the C# side
 * drops the connection rather than resynchronizing, so do the same here).
 *
 * This module is transport- and runtime-agnostic: no Node, no DSH imports.
 */

export const MAX_MESSAGE_SIZE = 256 * 1024

/** A framed message encoded for the wire. */
export function encodeFrame(json: string): Uint8Array {
  const body = new TextEncoder().encode(json)
  if (body.byteLength > MAX_MESSAGE_SIZE) {
    throw new ProtocolError(
      `Request too large (${Math.round(body.byteLength / 1024)}KB > ${MAX_MESSAGE_SIZE / 1024}KB limit)`,
    )
  }
  const frame = new Uint8Array(4 + body.byteLength)
  new DataView(frame.buffer).setInt32(0, body.byteLength, true)
  frame.set(body, 4)
  return frame
}

export class ProtocolError extends Error {
  readonly kind = 'protocol' as const
}

/** Incremental frame reader: feed transport bytes in, get JSON strings out. */
export class FrameReader {
  private buffer = new Uint8Array(0)
  private state: 'length' | 'body' = 'length'
  private messageLength = 0

  /** Append bytes from the transport; returns every JSON message that completed. */
  push(chunk: Uint8Array): string[] {
    const merged = new Uint8Array(this.buffer.byteLength + chunk.byteLength)
    merged.set(this.buffer)
    merged.set(chunk, this.buffer.byteLength)
    this.buffer = merged

    const messages: string[] = []
    for (;;) {
      if (this.state === 'length') {
        if (this.buffer.byteLength < 4) return messages
        const length = new DataView(this.buffer.buffer, this.buffer.byteOffset).getInt32(0, true)
        if (length < 0 || length > MAX_MESSAGE_SIZE) {
          // Lost framing: refuse the connection, exactly like the C# server.
          throw new ProtocolError(`Invalid message length: ${length}`)
        }
        this.messageLength = length
        this.buffer = this.buffer.subarray(4)
        this.state = 'body'
      } else {
        if (this.buffer.byteLength < this.messageLength) return messages
        const body = this.buffer.subarray(0, this.messageLength)
        this.buffer = this.buffer.subarray(this.messageLength)
        this.state = 'length'
        messages.push(new TextDecoder('utf-8').decode(body))
      }
    }
  }
}
