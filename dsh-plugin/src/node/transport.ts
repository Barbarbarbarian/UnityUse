/** Node.js transport for the UnityUse protocol: named pipes and TCP.
 *
 * This is the ONLY module that touches Node I/O. `src/core/` must never
 * import from here (see tests/core/boundary.test.ts).
 */

import { connect as netConnect } from 'node:net'
import type { Socket } from 'node:net'
import type { ConnectionTarget } from '../core/connection.ts'
import type { Transport } from '../core/client.ts'

/** Windows named pipes live under the `\\.\pipe\` device path. */
const WINDOWS_PIPE_PREFIX = '\\\\.\\pipe\\'

/** Platform-qualified pipe path (C# side: `\\.\pipe\<name>` on Windows, `/tmp/<name>` on Unix). */
export function pipePath(name: string): string {
  return process.platform === 'win32' ? `${WINDOWS_PIPE_PREFIX}${name}` : `/tmp/${name}`
}

/** Default {@link Transport} backed by Node's `net` module (pipes and TCP alike). */
export class NetTransport implements Transport {
  private socket: Socket | undefined
  private reader: ((chunk: Uint8Array | undefined) => void) | undefined
  private readonly buffered: Uint8Array[] = []

  /**
   * The Editor pipe is single-instance and the server disposes/recreates it
   * between clients: right after a disconnect the pipe briefly does not exist
   * (ENOENT) or is busy (EPIPE/EACCES on Windows). Retry within this window
   * so back-to-back stateless commands behave like the C# CLI.
   */
  private static readonly CONNECT_RETRY_MS = 250
  private static readonly CONNECT_RETRY_BUDGET_MS = 5_000

  async connect(target: ConnectionTarget): Promise<void> {
    const deadline = Date.now() + NetTransport.CONNECT_RETRY_BUDGET_MS
    for (;;) {
      try {
        this.socket = await new Promise<Socket>((resolve, reject) => {
          const socket = target.kind === 'pipe'
            ? netConnect(pipePath(target.name))
            : netConnect({ host: target.host, port: target.port })
          socket.once('connect', () => resolve(socket))
          socket.once('error', reject)
        })
        break
      } catch (error) {
        const code = (error as NodeJS.ErrnoException).code
        const transient = code === 'ENOENT' || code === 'EPIPE' || code === 'ETIMEDOUT'
        if (!transient || Date.now() + NetTransport.CONNECT_RETRY_MS > deadline) throw error
        await new Promise((resolve) => setTimeout(resolve, NetTransport.CONNECT_RETRY_MS))
      }
    }
    this.socket.setNoDelay(true)
    this.socket.on('data', (chunk: Buffer) => this.deliver(new Uint8Array(chunk)))
    this.socket.on('end', () => this.deliver(undefined))
    this.socket.on('error', () => this.deliver(undefined))
  }

  async write(bytes: Uint8Array): Promise<void> {
    const socket = this.requireSocket()
    if (!socket.write(bytes)) {
      await new Promise<void>((resolve) => socket.once('drain', resolve))
    }
  }

  async read(): Promise<Uint8Array | undefined> {
    const buffered = this.buffered.shift()
    if (buffered !== undefined) return buffered
    return new Promise((resolve) => { this.reader = resolve })
  }

  close(): void {
    this.reader?.(undefined)
    this.reader = undefined
    this.socket?.destroy()
    this.socket = undefined
  }

  private deliver(chunk: Uint8Array | undefined): void {
    const waiting = this.reader
    if (waiting !== undefined) {
      this.reader = undefined
      waiting(chunk)
    } else if (chunk !== undefined) {
      this.buffered.push(chunk)
    }
  }

  private requireSocket(): Socket {
    if (this.socket === undefined) throw new Error('NetTransport is not connected')
    return this.socket
  }
}
