/** Node.js transport for the UnityUse protocol: named pipes and TCP.
 *
 * This is the ONLY module in the shared library that touches the network —
 * `src/core/` must never import from here (see tests/boundary.test.ts).
 */

import { connect as netConnect } from 'node:net'
import type { Socket } from 'node:net'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import type { ConnectionTarget } from '../core/connection.ts'
import type { Transport } from '../core/client.ts'
import { trace as dshTrace } from './log.ts'

/** Windows named pipes live under the `\\.\pipe\` device path. */
const WINDOWS_PIPE_PREFIX = '\\\\.\\pipe\\'

/** Platform-qualified socket path for a pipe name. The Unity-side server is
 * .NET's NamedPipeServerStream, which lays Unix sockets at
 * `GetTempPath()/CoreFxPipe_<name>` — Linux: /tmp/CoreFxPipe_<name>, macOS:
 * $TMPDIR (=/var/folders/<…>/T/), NOT /tmp. Unlike a .NET client, Node
 * connects to the literal path with no prefix magic, so it must be added
 * here (a literal /tmp/<name> never exists on Unix). Windows keeps the
 * device path. */
export function pipePath(name: string): string {
  return process.platform === 'win32' ? `${WINDOWS_PIPE_PREFIX}${name}` : join(tmpdir(), `CoreFxPipe_${name}`)
}

/** `NetTransport` construction hooks. */
export interface NetTransportOptions {
  /** Wire-level trace sink. Defaults to the DSH plugin's file log; a client
   * with its own log name injects the `trace` of its `createFileLog(...)`. */
  trace?: (line: string) => void
  /** How long `connect` keeps retrying inside the single-instance rebuild
   * window. Default 5 s; the CLI passes its own connect timeout. */
  connectRetryBudgetMs?: number
}

/** Default {@link Transport} backed by Node's `net` module (pipes and TCP alike). */
export class NetTransport implements Transport {
  private socket: Socket | undefined
  private reader: ((chunk: Uint8Array | undefined) => void) | undefined
  private readonly buffered: Uint8Array[] = []
  private readonly trace: (line: string) => void
  private readonly connectRetryBudgetMs: number

  constructor(options: NetTransportOptions = {}) {
    this.trace = options.trace ?? dshTrace
    this.connectRetryBudgetMs = options.connectRetryBudgetMs ?? NetTransport.CONNECT_RETRY_BUDGET_MS
  }

  /**
   * The Editor pipe is single-instance and the server disposes/recreates it
   * between clients: right after a disconnect the pipe briefly does not exist
   * (ENOENT) or is busy (EPIPE/EACCES on Windows). Retry within this window
   * so back-to-back stateless commands behave like the C# CLI.
   */
  private static readonly CONNECT_RETRY_MS = 250
  private static readonly CONNECT_RETRY_BUDGET_MS = 5_000

  /** Set once the peer is gone (EOF, socket error or a local close). The end
   * event can arrive before anyone is reading — a server that accepts a
   * request and drops the link without answering does exactly that — and
   * without remembering it, the next read would wait for an end that already
   * happened and only a timeout would end it. */
  private ended = false

  async connect(target: ConnectionTarget): Promise<void> {
    this.ended = false
    const deadline = Date.now() + this.connectRetryBudgetMs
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
        this.trace(`connect ${describe(target)} failed (${code ?? error}) — retrying`)
        const transient = code === 'ENOENT' || code === 'EPIPE' || code === 'ETIMEDOUT'
        if (!transient || Date.now() + NetTransport.CONNECT_RETRY_MS > deadline) throw error
        await new Promise((resolve) => setTimeout(resolve, NetTransport.CONNECT_RETRY_MS))
      }
    }
    this.trace(`connect ${describe(target)} ok`)
    this.socket.setNoDelay(true)
    this.socket.on('data', (chunk: Buffer) => this.deliver(new Uint8Array(chunk)))
    this.socket.on('end', () => this.deliver(undefined))
    this.socket.on('error', () => this.deliver(undefined))
  }

  /** Resolves once the bytes are handed to the OS; REJECTS when the link is
   * gone. A caller must be able to tell "not sent" from "sent, no answer" —
   * the C# clients branch on exactly that (an I/O error during send is safe
   * to retry, a lost answer is not). */
  async write(bytes: Uint8Array): Promise<void> {
    this.trace(`write ${bytes.length}B ${frameSnippet(bytes)}`)
    if (this.ended) throw new Error('the connection is closed')
    const socket = this.requireSocket()
    await new Promise<void>((resolve, reject) => {
      socket.write(bytes, (error) => {
        if (error) reject(error)
        else resolve()
      })
    })
  }

  async read(): Promise<Uint8Array | undefined> {
    const buffered = this.buffered.shift()
    if (buffered !== undefined) return buffered
    if (this.ended) return undefined
    return new Promise((resolve) => { this.reader = resolve })
  }

  close(): void {
    this.trace('close')
    this.ended = true
    this.reader?.(undefined)
    this.reader = undefined
    this.socket?.destroy()
    this.socket = undefined
  }

  private deliver(chunk: Uint8Array | undefined): void {
    if (chunk === undefined) this.ended = true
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

function describe(target: ConnectionTarget): string {
  return target.kind === 'pipe' ? `pipe ${target.name}` : `tcp ${target.host}:${target.port}`
}

/** First bytes of the frame payload (after the 4-byte length prefix) for DEBUG traces. */
function frameSnippet(bytes: Uint8Array): string {
  return new TextDecoder().decode(bytes.subarray(4, Math.min(bytes.length, 4 + 120)))
}
