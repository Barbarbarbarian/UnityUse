/** The golden harness, shared by the recorder (which drives UnityUse.exe) and
 * the replays (which drive this engine in-process and through the bundle).
 * See golden-cases.ts for the idea. */

import { spawn } from 'node:child_process'
import { existsSync, mkdirSync, mkdtempSync, readFileSync, realpathSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join } from 'node:path'
import { pipeNameOf, projectPathOf, startFakeUnity } from './fake-unity.ts'
import type { FakeInstance, FakeUnity } from './fake-unity.ts'
import type { GoldenCase } from './golden-cases.ts'
import { reserveReleasedPort } from './helpers.ts'

export const GOLDEN_DIR = join(import.meta.dirname, 'golden')
const PROCESS_GUARD_MS = 180_000

/** One request an engine put on the wire, as the scripted Unity received it. */
export interface WireRequest {
  readonly instance: string
  readonly command: string
  /** The parameters object (keys sorted), or null when the request carried none. */
  readonly params: unknown
}

/** What the recorder saves per case. */
export interface GoldenRecord {
  readonly id: string
  readonly env: Readonly<Record<string, string>>
  readonly exitCode: number | null
  readonly stdout: string
  readonly stderr: string
  /** Every request the scripted instances received, in arrival order. */
  readonly requests: readonly WireRequest[]
  /** `.unityuse/connection` after the run; null when there is none. */
  readonly saved: string | null
}

const SCRUBBED = ['UNITYUSE_JSON', 'UNITYUSE_LOG_FILE', 'UNITYUSE_DEBUG', 'UNITYUSE_TEST_UNITY_RUNNING'] as const

/** The process environment without this CLI's switches, plus the case's own. */
export function cleanEnv(extra: Readonly<Record<string, string>> = {}): NodeJS.ProcessEnv {
  const env: NodeJS.ProcessEnv = { ...process.env }
  for (const name of SCRUBBED) delete env[name]
  // NU-190: the no-instances triage text depends on whether a Unity process is
  // live — pin the probe OFF unless a case opts in with '1', so goldens record
  // identically on machines with and without a running editor (both engines
  // honor the same variable)
  env['UNITYUSE_TEST_UNITY_RUNNING'] = '0'
  return { ...env, ...extra }
}

// ── setting a case up ─────────────────────────────────────────────────────────

/** A case, set up: a fresh run directory with its files in place, its scripted
 * instances listening, its placeholders resolved. */
export interface CaseRig {
  readonly goldenCase: GoldenCase
  readonly dir: string
  /** null when the case scripts no Unity. */
  readonly fake: FakeUnity | null
  readonly instances: readonly FakeInstance[]
  readonly argv: readonly string[]
  /** What the case pipes to the engine's stdin; null = nothing was piped. */
  readonly stdin: string | null
}

export async function setupCase(goldenCase: GoldenCase): Promise<CaseRig> {
  // Realpath'd: on the Windows runners TEMP is spelled in 8.3 short form
  // (RUNNER~1), while the C# engine echoes its current directory in the long form
  // — the placeholder swaps must see the same string both engines print
  const dir = realpathSync(mkdtempSync(join(tmpdir(), 'unityuse-golden-')))
  const instances = goldenCase.unity ?? []
  const fake = instances.length > 0 ? await startFakeUnity(instances, dir) : null
  const closedPort = goldenCase.closedPort === true ? await reserveReleasedPort() : null

  const fill = (text: string): string => fillPlaceholders(text, dir, instances, fake, closedPort)
  for (const [path, content] of Object.entries(goldenCase.files ?? {})) {
    const target = join(dir, fill(path))
    mkdirSync(dirname(target), { recursive: true })
    writeFileSync(target, fill(content))
  }
  const stdin = goldenCase.stdin === undefined ? null : fill(goldenCase.stdin)
  return { goldenCase, dir, fake, instances, argv: goldenCase.argv.map(fill), stdin }
}

export async function teardownCase(rig: CaseRig): Promise<void> {
  await rig.fake?.close()
  rmSync(rig.dir, { recursive: true, force: true })
}

/** `<PIPE>`, `<PORT>` and `<PROJECT>` stand for the first scripted instance that
 * has the thing; `<PIPE:name>` etc. for a named one. `<PROJECT-POSIX[:name]>` is
 * the same path in the POSIX drive-letter spelling (`/c/...`, what a Git Bash or
 * WSL entrance hands over — NU-163). `<CLOSED_PORT>` is a port nothing listens on.
 * A placeholder nothing answers for is left as written, so it shows up in a golden
 * instead of failing silently. */
function fillPlaceholders(
  text: string,
  dir: string,
  instances: readonly FakeInstance[],
  fake: FakeUnity | null,
  closedPort: number | null,
): string {
  const filled = text.replace(/<(PIPE|PORT|PROJECT)(-POSIX)?(?::([\w.-]+))?>/g, (whole, kind: string, posix: string | undefined, name: string | undefined) => {
    for (const [index, instance] of instances.entries()) {
      if (name !== undefined && instance.name !== name) continue
      if (kind === 'PROJECT') {
        const path = projectPathOf(instance, dir)
        return posix === undefined ? path : posixDriveSpelling(path)
      }
      if (kind === 'PIPE' && instance.tcp !== true) return pipeNameOf(instance, dir)
      if (kind === 'PORT' && fake?.ports[index] != null) return String(fake.ports[index])
    }
    return whole
  })
  return closedPort === null ? filled : filled.replaceAll('<CLOSED_PORT>', String(closedPort))
}

/** `C:\a\b` → `/c/a/b`; a path without a Windows drive is itself (a Linux checkout's
 * paths have no drive letter, and the argument then pairs by its plain reading). */
function posixDriveSpelling(path: string): string {
  const drive = /^[A-Za-z]:[\\/](.*)$/.exec(path)
  if (drive === null) return path
  return `/${drive[0]![0]!.toLowerCase()}/${drive[1]!.replaceAll('\\', '/')}`
}

// ── normalizing what an engine printed ────────────────────────────────────────

export interface NormalizeScope {
  readonly dir: string
  readonly instances: readonly FakeInstance[]
  readonly fake: FakeUnity | null
  /** The case's output lists every live instance: only the scripted ones take
   * part in the comparison (see {@link GoldenCase.listsInstances}). */
  readonly listsInstances: boolean
}

/** Text that must read the same on every machine, in every build, from either engine:
 *  - LF line endings (the C# engine writes CRLF on Windows)
 *  - the run directory, the scripted instances' project paths, pipe names and
 *    TCP ports as placeholders (each recording gets fresh ones), and `/` for the
 *    separator right after one
 *  - how many OTHER instances are live, and which: a developer box may have real
 *    Editors running (CI has none), and the OS decides the listing order
 *  - the version and the build identity as `<VERSION>` / `<BUILD>`
 *  - engine-specific detail: stack traces, JSON-parser messages, socket error texts */
export function normalizeGolden(text: string, scope: NormalizeScope): string {
  let out = text.replace(/\r\n/g, '\n')
  const swap = (value: string, placeholder: string): void => {
    if (value === '') return
    out = out.split(value).join(placeholder)
    // the same path inside a JSON string, where a backslash is doubled
    const escaped = JSON.stringify(value).slice(1, -1)
    if (escaped !== value) out = out.split(escaped).join(placeholder)
  }
  scope.instances.forEach((instance, index) => {
    swap(projectPathOf(instance, scope.dir), `<PROJECT:${instance.name}>`)
    if (instance.tcp !== true) swap(pipeNameOf(instance, scope.dir), `<PIPE:${instance.name}>`)
    const port = scope.fake?.ports[index]
    if (port !== undefined && port !== null) {
      out = out.replace(new RegExp(`(127\\.0\\.0\\.1:)${port}(?!\\d)`, 'g'), `$1<PORT:${instance.name}>`)
      out = out.replace(new RegExp(`("port":\\s*)${port}(?!\\d)`, 'g'), `$1<PORT:${instance.name}>`)
    }
  })
  swap(scope.dir, '<CWD>')
  // The request id is the engine's own choice (a GUID), and Unity echoes it back
  // inside a response that --json passes through
  for (const { id } of scope.fake?.requests ?? []) swap(id, '<ID>')
  // The separator right after a path placeholder is the OS's: the C# engine is
  // recorded on Windows (`<CWD>\.unityuse`) and re-recorded on Linux (`<CWD>/.unityuse`)
  out = out.replace(/(<(?:CWD|PROJECT:[\w.-]+)>)\\+/g, '$1/')

  // How many others are live is no contract: the clause is dropped whole, so a
  // recording made next to two real Editors reads like one made next to none
  out = out
    .replace(/ — \d+ other instance\(s\) live(; use '[^']*' to switch)?/g, '')
    .replace(/found \d+ instances/g, 'found <N> instances')
    .replace(/\d+ live instances match/g, '<N> live instances match')
    .replace(/UnityUse (\S+) \(build (\S+)\)/g, 'UnityUse <VERSION> (build <BUILD>)')
    .replace(/"cli_version": "([^"]*)"/g, '"cli_version": "<VERSION>"')
    .replace(/"build": "([^"]*)"/g, '"build": "<BUILD>"')
    // NU-192: which CLI build flagged the skew is no contract (the recorded C#
    // engine and the replaying TS engine carry different build identities)
    .replace(/version skew: CLI (\S+) vs package/g, 'version skew: CLI <VERSION> vs package')
    // An id the engine minted itself (await_log's synthesized document never reaches Unity)
    .replace(/"id": ?"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}"/g, '"id":"<ID>"')
    // How long a wait took is no contract, only that it took within the budget
    .replace(/after waiting [\d.]+s/g, 'after waiting <WAIT>s')
    .replace(/("waited_ms": ?)-?\d+(?:\.\d+)?/g, '$1<WAIT>')

  // Engine-specific detail an agent reads past anyway.
  let lines = out.split('\n').filter((line) => !/^\s+at /.test(line) && !/^--- End of stack trace/.test(line))
  lines = lines.map((line) =>
    line
      .replace(/^\[UnityUse\] ERROR: .*$/, '[UnityUse] ERROR: <ENGINE-ERROR>')
      // Under --json the message is a string value: stop at its closing quote, so the document stays a document
      .replace(/TCP connection failed: [^"\n]*(?=")/, 'TCP connection failed: <SOCKET-ERROR>')
      .replace(/TCP connection failed: [^"\n]*$/, 'TCP connection failed: <SOCKET-ERROR>'),
  )
  // A message whose first words already say what went wrong, and whose remainder is
  // an engine's to phrase (a JSON parser's diagnostic, the OS's own file error): the
  // prefix stays, the rest is a placeholder — bare on a text line, or inside the
  // --json envelope's message string, which keeps its closing quote.
  // Inside the --json envelope the default encoder spells a quote \u0027 (both engines'
  // does): read as a quote again, so one rule covers the bare and the quoted line
  lines = lines.map((line) => (/^\s*"message": "(?:Invalid JSON for --args: |Failed to read --args-file )/.test(line) ? line.replaceAll('\\u0027', "'") : line))
  for (const { bare, quoted, placeholder } of SCOPED_MESSAGES) {
    lines = lines.map((line) => line.replace(quoted, `$1${placeholder}",`).replace(bare, `$1${placeholder}`))
  }
  if (scope.listsInstances) lines = keepScriptedInstances(lines, scope.instances)
  out = lines.join('\n')
  return out.replace(
    /(is not valid JSON \([^)]*\)): [^\n]* — re-pair to rewrite it/g,
    '$1: <JSON-ERROR> — re-pair to rewrite it',
  )
}

/** Messages whose first words say what went wrong and whose remainder is the
 * engine's to phrase (a JSON parser's diagnostic, the OS's own file error). `bare`
 * matches the text-mode line, `quoted` the same message inside the --json envelope's
 * string — whose closing quote the replacement puts back. */
const SCOPED_MESSAGES: ReadonlyArray<{ readonly bare: RegExp; readonly quoted: RegExp; readonly placeholder: string }> = [
  {
    bare: /^(Error: Invalid JSON for --args: ).*$/,
    quoted: /^(\s*"message": "Invalid JSON for --args: ).*",$/,
    placeholder: '<ARGS-ERROR>',
  },
  {
    bare: /^(Error: Failed to read --args-file '[^']*': ).*$/,
    quoted: /^(\s*"message": "Failed to read --args-file .*?': ).*",$/,
    placeholder: '<FILE-ERROR>',
  },
]

/** An instance listing (`  1. <name>  <path>`) reduced to the scripted instances:
 * the others are dropped, the rest renumbered and sorted. The order of a listing
 * is the OS's enumeration order — the same on both engines of one run, different
 * on the next machine. */
function keepScriptedInstances(lines: string[], instances: readonly FakeInstance[]): string[] {
  const scripted = new Set(instances.map((instance) => instance.name))
  const out: string[] = []
  let block: { name: string; line: string }[] = []
  const flush = (): void => {
    if (block.length === 0) return
    block
      .sort((a, b) => a.name.localeCompare(b.name))
      .forEach((entry, index) => out.push(entry.line.replace(/^ {2}\d+\./, `  ${index + 1}.`)))
    block = []
  }
  for (const line of lines) {
    const match = /^ {2}\d+\. (\S+)/.exec(line)
    if (match === null) {
      flush()
      out.push(line)
    } else if (scripted.has(match[1]!)) {
      block.push({ name: match[1]!, line })
    }
  }
  flush()
  return out
}

/** JSON with sorted keys at every level: the same parameters serialize in a
 * different key order (and with different escaping) on the two engines. */
function canonical(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(canonical)
  if (typeof value === 'object' && value !== null) {
    const record = value as Record<string, unknown>
    return Object.fromEntries(Object.keys(record).sort().map((key) => [key, canonical(record[key])]))
  }
  return value
}

/** The requests an engine put on the wire, as far as they are a contract:
 * grouped per instance (instances sorted — in which order the probes reach
 * different instances is the OS's enumeration order) and in arrival order
 * within one. The pairing proof is reduced to a marker: it is derived from a
 * nonce the server picks per connection, so it differs on every run — whether it
 * was RIGHT is what the scripted gate answered, and that is in the output.
 *
 * await_log asks get_logs again and again, each time on a fresh connection (a
 * ping, and an auth over TCP, go before the ask). After an instance's first ask,
 * every later identical one closes one more such round: the rounds are folded
 * into the first — how many a wait took is timing, not contract. */
export function wireRequests(fake: FakeUnity | null): WireRequest[] {
  const byInstance = new Map<string, WireRequest[]>()
  // Per instance: the parameters it was first asked get_logs with, and whether a poll round is open
  const polls = new Map<string, { readonly params: string; inCycle: boolean }>()
  for (const request of fake?.requests ?? []) {
    const params = canonical(request.params) as Record<string, unknown> | null
    const proof =
      request.command === 'auth' && params !== null && typeof params === 'object' ? { ...params, proof: '<PROOF>' } : params
    const list = byInstance.get(request.instance) ?? []
    const poll = polls.get(request.instance)
    if (request.command === 'get_logs' && poll === undefined) {
      polls.set(request.instance, { params: JSON.stringify(params), inCycle: true })
    } else if (poll !== undefined) {
      if (request.command === 'get_logs' && JSON.stringify(params) === poll.params) {
        poll.inCycle = true
        continue
      }
      if (poll.inCycle && (request.command === 'ping' || request.command === 'auth')) continue
      poll.inCycle = false
    }
    list.push({ instance: request.instance, command: request.command, params: proof })
    byInstance.set(request.instance, list)
  }
  return [...byInstance.keys()].sort().flatMap((instance) => byInstance.get(instance)!)
}

/** The cases a run is narrowed to — for iterating on a few: `UNITYUSE_GOLDEN_ONLY=id1,id2`
 * (the recorder also takes `--only id1,id2`) replays those alone. Absent: every case.
 * The narrowed runs are a shortcut only; what is committed is recorded and replayed whole. */
export function onlyCases<T extends { readonly id: string }>(cases: readonly T[], argument?: string): readonly T[] {
  const ids = argument ?? process.env['UNITYUSE_GOLDEN_ONLY']
  if (ids === undefined || ids === '') return cases
  const wanted = new Set(ids.split(','))
  const missing = [...wanted].filter((id) => !cases.some((goldenCase) => goldenCase.id === id))
  if (missing.length > 0) throw new Error(`no golden case: ${missing.join(', ')}`)
  return cases.filter((goldenCase) => wanted.has(goldenCase.id))
}

function readSavedConnection(dir: string): string | null {
  const path = join(dir, '.unityuse', 'connection')
  return existsSync(path) ? readFileSync(path, 'utf-8').trim() : null
}

export interface EngineOutcome {
  readonly status: number | null
  readonly stdout: string
  readonly stderr: string
}

/** What the recorder stores for one finished run. */
export function buildRecord(rig: CaseRig, outcome: EngineOutcome): GoldenRecord {
  const scope: NormalizeScope = {
    dir: rig.dir,
    instances: rig.instances,
    fake: rig.fake,
    listsInstances: rig.goldenCase.listsInstances === true,
  }
  return {
    id: rig.goldenCase.id,
    env: rig.goldenCase.env ?? {},
    exitCode: outcome.status,
    stdout: normalizeGolden(outcome.stdout, scope),
    stderr: normalizeGolden(outcome.stderr, scope),
    requests: wireRequests(rig.fake),
    saved: normalizeGolden(readSavedConnection(rig.dir) ?? '', scope) || null,
  }
}

// ── running an engine ─────────────────────────────────────────────────────────

/** Run an external engine to completion and collect its output. Asynchronous on
 * purpose: the scripted instances listen in THIS process and must stay alive
 * to answer while the engine runs. `stdin` is piped to the engine; without it
 * the engine's stdin is the null device, as for a command run by an agent. */
export function runProcess(command: readonly string[], cwd: string, env: NodeJS.ProcessEnv, stdin: string | null = null): Promise<EngineOutcome> {
  return new Promise<EngineOutcome>((resolve, reject) => {
    const child = spawn(command[0]!, command.slice(1), { cwd, env, windowsHide: true, stdio: [stdin === null ? 'ignore' : 'pipe', 'pipe', 'pipe'] })
    if (stdin !== null) child.stdin!.end(stdin)
    const stdout: Buffer[] = []
    const stderr: Buffer[] = []
    child.stdout!.on('data', (chunk: Buffer) => stdout.push(chunk))
    child.stderr!.on('data', (chunk: Buffer) => stderr.push(chunk))
    const guard = setTimeout(() => {
      child.kill()
      reject(new Error(`the engine did not exit within ${PROCESS_GUARD_MS}ms`))
    }, PROCESS_GUARD_MS)
    child.once('error', (error) => {
      clearTimeout(guard)
      reject(error)
    })
    child.once('close', (status) => {
      clearTimeout(guard)
      resolve({ status, stdout: Buffer.concat(stdout).toString('utf-8'), stderr: Buffer.concat(stderr).toString('utf-8') })
    })
  })
}

/** First place two texts diverge, for a readable assertion message. */
export function firstDivergence(expected: string, actual: string): string {
  const expectedLines = expected.split('\n')
  const actualLines = actual.split('\n')
  const limit = Math.max(expectedLines.length, actualLines.length)
  for (let i = 0; i < limit; i++) {
    if (expectedLines[i] !== actualLines[i]) {
      const at = `line ${i + 1}`
      if (expectedLines[i] === undefined) return `${at}: unexpected extra line ${JSON.stringify(actualLines[i])}`
      if (actualLines[i] === undefined) return `${at}: missing line ${JSON.stringify(expectedLines[i])}`
      return `${at}:\n  expected: ${JSON.stringify(expectedLines[i])}\n  actual:   ${JSON.stringify(actualLines[i])}`
    }
  }
  return '(no divergence found)'
}
