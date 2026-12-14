/** A scripted stand-in for the Unity side, for the parity tests.
 *
 * A "pipe" instance listens on a REAL named pipe (Windows: `\\.\pipe\unity_use_<name>_<hash>`;
 * Unix: the `CoreFxPipe_…` socket .NET clients look for), so both engines find it
 * exactly where they look for a running Editor: the C# engine enumerates, probes
 * and connects with its own production code, and so does this one. A "TCP"
 * instance listens on 127.0.0.1 and stands for a remote Player — with the real
 * server's pairing-token gate when it is given a token.
 *
 * What an instance answers is scripted per test case. Everything here is
 * short-lived: start it, run commands against it, stop it.
 */

import { createHash, randomBytes } from 'node:crypto'
import { createServer, type Server, type Socket } from 'node:net'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import type { PipeInfo } from '../src/connection/types.ts'

/** What an instance reports when pinged — the fields of Unity's PingResult. */
export interface FakePing {
  readonly status: string
  readonly timestamp: string
  readonly unity_version: string | null
  readonly render_pipeline: string | null
  readonly current_scene: string | null
  readonly is_playing: boolean
  readonly is_editor: boolean
  readonly run_in_background: boolean
  readonly editor_interaction_mode: string | null
  readonly package_is_link: boolean | null
  readonly package_path: string | null
  readonly package_version: string | null
  readonly log_file_path: string | null
  readonly project_path: string
}

/** Scripted ways to misbehave on a command, in place of a response frame. */
export type FakeBehavior = 'close' | 'hang' | 'garbage'

/** The answers to a polled command (await_log asks get_logs again and again): the
 * first request gets `first`, every later one `then` — as if the log grew in between. */
export interface ScriptedSequence {
  readonly first: string
  readonly then: string
}

export interface FakeInstance {
  /** Project base name. The pipe is `unity_use_<name>_<hash>`; the default project
   * path is `<run dir>/<name>`. */
  readonly name: string
  /** Pipe hash suffix; defaults to the hash of the instance's project path. */
  readonly hash?: string
  /** The instance's project IS the run directory — the command runs inside the
   * project, so "the working directory identifies it" resolves to it. */
  readonly projectIsRunDir?: boolean
  /** Listen on TCP (127.0.0.1, an ephemeral port) instead of a named pipe — a remote Player. */
  readonly tcp?: boolean
  /** Protect the instance with a pairing token (the real server's gate; TCP only). */
  readonly token?: string
  /** Overrides for what `ping` reports. */
  readonly ping?: Readonly<Partial<FakePing>>
  /** The pipe exists but nothing answers — an Editor whose main loop is blocked. */
  readonly silent?: boolean
  /** What `ping` reports when asked for addons (include_addons=true); absent = no addon list. */
  readonly addons?: readonly unknown[]
  /** Reply per command in place of a response frame: the raw frame text, a
   * behavior, or for a polled command {@link ScriptedSequence}. `<ID>` in the text is
   * replaced with the request's id (a scripted response answers the request that
   * triggered it, like the real server); a command without an entry gets Unity's
   * unknown-command frame. */
  readonly respond?: Readonly<Record<string, string | FakeBehavior | ScriptedSequence>>
}

/** One request as it arrived, for asserting what an engine put on the wire. */
export interface FakeRequest {
  readonly instance: string
  readonly id: string
  readonly command: string
  /** The decoded parameters object; null when the request carried none or it was not JSON. */
  readonly params: unknown
}

export interface FakeUnity {
  /** Per instance: its pipe name (a pipe instance) or `name@127.0.0.1:<port>` (a TCP one). */
  readonly addresses: readonly string[]
  /** Per instance: the listening TCP port, or null for a pipe instance. */
  readonly ports: readonly (number | null)[]
  /** Every request received so far, oldest first. */
  readonly requests: readonly FakeRequest[]
  /** Instance `index` as a probe reports it — for tests that script what discovery sees. */
  info(index: number): PipeInfo
  /** Close every listener. Resolves once they are gone. */
  close(): Promise<void>
}

/** A timestamp no real clock produces, so a test can always spot it in output. */
export const STAMP = '2026-01-02T03:04:05.6789012+00:00'

/** The frame Unity sends when it knows no such command. */
export const unknownCommandFrame = (command: string): string =>
  `{"Error":"Unknown command: ${command}","protocol_version":1}`

/** Unity's success envelope around `result`, in its key order. */
export function okFrame(result: unknown): string {
  return `{"id":"<ID>","success":true,"result":${JSON.stringify(result)},"timestamp":"${STAMP}","protocol_version":1,"_reminder":null}`
}

const sha256Hex = (text: string): string => createHash('sha256').update(text, 'utf-8').digest('hex')

/** The project path the instance reports: the scripted one, the run directory, else `<run dir>/<name>`. */
export function projectPathOf(instance: FakeInstance, runDir: string): string {
  return instance.ping?.project_path ?? (instance.projectIsRunDir === true ? runDir : join(runDir, instance.name))
}

/** `unity_use_<name>_<hash>` — the package's hashed pipe name: the first 8 hex
 * characters of SHA-256 over the normalized project path. */
export function pipeNameOf(instance: FakeInstance, runDir: string): string {
  const normalized = projectPathOf(instance, runDir).replaceAll('\\', '/').replace(/\/+$/, '').toLowerCase()
  const hash = instance.hash ?? sha256Hex(normalized).slice(0, 8)
  return `unity_use_${instance.name}_${hash}`
}

/** What a probe fills in for an Editor's project: letters, digits and `_` kept, lower-cased. */
function baseName(name: string): string {
  return name.replaceAll(/[^\p{L}\p{Nd}_]/gu, '_').toLowerCase()
}

/** Where a pipe lives: the device path on Windows, .NET's CoreFxPipe_ socket elsewhere. */
export function socketPath(pipe: string): string {
  return process.platform === 'win32' ? `\\\\.\\pipe\\${pipe}` : join(tmpdir(), `CoreFxPipe_${pipe}`)
}

export async function startFakeUnity(instances: readonly FakeInstance[], runDir: string): Promise<FakeUnity> {
  const requests: FakeRequest[] = []
  const sockets = new Set<Socket>()
  const servers: Server[] = []
  const ports: (number | null)[] = []
  const addresses: string[] = []

  for (const instance of instances) {
    const index = addresses.length
    const server = createServer((socket) => {
      sockets.add(socket)
      socket.on('close', () => sockets.delete(socket))
      serve(instance, index, socket, requests, runDir)
    })
    await new Promise<void>((resolve, reject) => {
      server.once('error', reject)
      if (instance.tcp === true) {
        server.listen(0, '127.0.0.1', () => {
          server.removeListener('error', reject)
          resolve()
        })
      } else {
        server.listen(socketPath(pipeNameOf(instance, runDir)), () => {
          server.removeListener('error', reject)
          resolve()
        })
      }
    })
    servers.push(server)
    const port = instance.tcp === true ? (server.address() as { port: number }).port : null
    ports.push(port)
    addresses.push(port === null ? pipeNameOf(instance, runDir) : `${instance.name}@127.0.0.1:${port}`)
  }

  return {
    addresses,
    ports,
    requests,
    info: (index) => {
      const instance = instances[index]!
      const port = ports[index] ?? null
      return {
        name: addresses[index]!.split('@')[0]!,
        projectName: baseName(instance.name),
        host: port === null ? null : '127.0.0.1',
        port,
        version: 1,
        projectPath: projectPathOf(instance, runDir),
        unityVersion: instance.ping?.unity_version ?? '2022.3.62f3c1',
        isEditor: instance.ping?.is_editor ?? true,
        responding: !instance.silent,
      }
    },
    close: async () => {
      for (const socket of sockets) socket.destroy()
      await Promise.all(servers.map((server) => new Promise<void>((resolve) => server.close(() => resolve()))))
    },
  }
}

interface Session {
  /** null when the instance is not token-protected. */
  nonce: string | null
  authenticated: boolean
}

function serve(instance: FakeInstance, index: number, socket: Socket, requests: FakeRequest[], runDir: string): void {
  socket.on('error', () => {})
  const protectedInstance = instance.tcp === true && instance.token !== undefined
  // One nonce per connection, like the real server's gate
  const session: Session = { nonce: protectedInstance ? randomBytes(16).toString('hex') : null, authenticated: !protectedInstance }
  let buffered = Buffer.alloc(0)
  socket.on('data', (chunk: Buffer) => {
    buffered = Buffer.concat([buffered, chunk])
    for (;;) {
      if (buffered.length < 4) return
      const length = buffered.readInt32LE(0)
      if (buffered.length < 4 + length) return
      const frame = buffered.subarray(4, 4 + length).toString('utf-8')
      buffered = buffered.subarray(4 + length)
      answer(instance, index, session, socket, frame, requests, runDir)
    }
  })
}

function answer(
  instance: FakeInstance,
  index: number,
  session: Session,
  socket: Socket,
  frameText: string,
  requests: FakeRequest[],
  runDir: string,
): void {
  let request: { id?: unknown; command?: unknown; parameters_json?: unknown }
  try {
    request = JSON.parse(frameText) as typeof request
  } catch {
    return // not JSON: a real server would be out of sync too
  }
  const id = typeof request.id === 'string' ? request.id : ''
  const command = typeof request.command === 'string' ? request.command : ''
  const parametersJson = typeof request.parameters_json === 'string' ? request.parameters_json : null
  requests.push({ instance: instance.name, id, command, params: safeParse(parametersJson) })

  if (!session.authenticated) {
    authGate(instance, session, socket, id, command, parametersJson)
    return
  }
  if (instance.silent === true) return

  // A behavior keyword is a string too: it is checked before "a scripted frame"
  const script = instance.respond?.[command]
  const frame =
    isSequence(script) ? (requests.filter((earlier) => earlier.instance === instance.name && earlier.command === command).length === 1 ? script.first : script.then) : script
  if (frame === 'close') {
    socket.destroy()
    return
  }
  if (frame === 'hang') return
  if (frame === 'garbage') {
    socket.write('not json at all')
    return
  }
  if (typeof frame === 'string') {
    send(socket, frame.split('<ID>').join(id))
    return
  }
  if (command === 'ping') {
    // include_addons=true is what makes Unity attach the list (pair asks for it)
    const includeAddons = (safeParse(parametersJson) as { include_addons?: unknown } | null)?.include_addons === true
    send(socket, okFrame({ ...defaultPing(instance, runDir), ...(includeAddons && instance.addons ? { addons: instance.addons } : {}) }).split('<ID>').join(id))
    return
  }
  send(socket, unknownCommandFrame(command))
}

/** The real server's gate (TcpTransportServer.HandleAuthGate), frame for frame. */
function authGate(instance: FakeInstance, session: Session, socket: Socket, id: string, command: string, parametersJson: string | null): void {
  if (command === 'auth') {
    const proof = (safeParse(parametersJson) as { proof?: unknown } | null)?.proof
    const expected = sha256Hex(`${sha256Hex(instance.token!)}${session.nonce}`)
    const authenticated = proof === expected
    session.authenticated = authenticated
    send(
      socket,
      JSON.stringify(
        authenticated
          ? { id, success: true, result: { authenticated: true } }
          : {
              id,
              success: false,
              error: {
                code: 'AUTH_FAILED',
                message: 'Invalid pairing proof. Compute proof = sha256(pairingHashHex+nonce); pairingHashHex = sha256(token).',
              },
            },
      ),
    )
  } else {
    // The challenge's message quotes the JSON the client must send, escaped quotes and all
    send(
      socket,
      JSON.stringify({
        id,
        success: false,
        error: {
          code: 'AUTH_REQUIRED',
          message:
            "This Player requires a pairing token. Send command 'auth' with parameters_json "
            + '{\\"proof\\":\\"<sha256(pairingHashHex+nonce)>\\"} (pairingHashHex = sha256(token), hex lowercase).',
        },
        nonce: session.nonce,
      }),
    )
  }
}

function isSequence(script: string | FakeBehavior | ScriptedSequence | undefined): script is ScriptedSequence {
  return typeof script === 'object' && script !== null
}

function defaultPing(instance: FakeInstance, runDir: string): FakePing {
  return {
    status: 'ok',
    timestamp: STAMP,
    unity_version: '2022.3.62f3c1',
    render_pipeline: 'URP',
    current_scene: 'SampleScene',
    is_playing: false,
    is_editor: true,
    run_in_background: true,
    editor_interaction_mode: 'no_throttling',
    package_is_link: false,
    package_path: 'Packages/com.cybermaestro.unityuse',
    package_version: '1.0.1',
    log_file_path: null,
    project_path: projectPathOf(instance, runDir),
    ...instance.ping,
  }
}

/** The length-prefixed frame, the way Unity writes it. */
function send(socket: Socket, text: string): void {
  const body = Buffer.from(text, 'utf-8')
  const header = Buffer.alloc(4)
  header.writeInt32LE(body.length, 0)
  socket.write(Buffer.concat([header, body]))
}

function safeParse(text: string | null): unknown {
  if (text === null) return null
  try {
    return JSON.parse(text)
  } catch {
    return null
  }
}

