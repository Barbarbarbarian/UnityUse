/** Integration smoke test against a live Unity editor (file-form workflow,
 * exactly how a DSH agent drives it: host writes the .ucmd into the project,
 * execute_script takes script_path, delete_on_success cleans up).
 *
 * Usage: node scripts/smoke.ts <projectDir>   (or set UNITYUSE_SMOKE_PROJECT)
 */

import { writeFileSync, rmSync, readdirSync } from 'node:fs'
import { join } from 'node:path'
import { tmpdir } from 'node:os'
import { NetTransport } from '../src/node/transport.ts'
import { requestCommand, requestFull, requestWith } from '../src/core/client.ts'
import { makeRequestWith, UnityUseError } from '../src/core/envelope.ts'
import { resolveProjectPipe } from '../src/core/connection.ts'

const projectDir = process.argv[2] ?? process.env.UNITYUSE_SMOKE_PROJECT
if (!projectDir) {
  console.error('Usage: node scripts/smoke.ts <projectDir>   (or set UNITYUSE_SMOKE_PROJECT)')
  process.exit(2)
}
const projectName = projectDir.split('/').pop() ?? 'unitysandbox'

// 哈希命名（2026-10-27）后按名构造管道名不可靠：枚举活管道再按基名消歧
const pipeNames = new Set<string>()
const pipeDirs = process.platform === 'win32'
  ? ['\\\\.\\pipe\\']
  : [...new Set([tmpdir().replace(/\/$/, ''), '/tmp'])]
for (const dir of pipeDirs) {
  let entries: string[]
  try {
    entries = readdirSync(dir)
  } catch {
    continue
  }
  for (const entry of entries) {
    if (entry.startsWith('unity_use_')) {
      pipeNames.add(entry)
    } else if (process.platform !== 'win32' && entry.startsWith('CoreFxPipe_unity_use_')) {
      pipeNames.add(entry.slice('CoreFxPipe_'.length))
    }
  }
}
const target = resolveProjectPipe(projectName, [...pipeNames].map((name) => ({ name })))
const transport = new NetTransport()

let failures = 0

async function step(label: string, body: () => Promise<unknown>): Promise<boolean> {
  try {
    const value = await body()
    console.log(`[ok] ${label}:`, JSON.stringify(value)?.slice(0, 500))
    return true
  } catch (error) {
    if (error instanceof UnityUseError) {
      console.error(`[fail] ${label}: [${error.type}] ${error.code ?? ''} ${error.message}`)
    } else {
      console.error(`[fail] ${label}:`, error)
    }
    return false
  }
}

const assert = (label: string, condition: boolean, detail: string): boolean => {
  if (!condition) { failures++; console.error(`[fail] ${label}: ${detail}`); return false }
  console.log(`[ok] ${label}`)
  return true
}

// 1. Simple read: recent console logs.
if (!(await step('get_logs(count=3)', () =>
  requestWith(transport, target, 'get_logs', { count: 3 }, { timeoutMs: 15_000 })))) failures++

// 2. File-form execute: write a sentinel .ucmd into the project, run it, clean up.
const token = Date.now()
const relPath = `dsh_plugin_smoke_${token}.ucmd`
const sentinel = `DSH_PLUGIN_SMOKE_${token}`
writeFileSync(join(projectDir, relPath), `Debug.Log("${sentinel}");\nreturn 42;\n`)

if (!(await step(`execute_script(${relPath})`, () =>
  requestWith(transport, target, 'execute_script', { script_path: relPath, delete_on_success: true }, { timeoutMs: 30_000 })))) failures++

await new Promise((resolve) => setTimeout(resolve, 1500)) // let the editor flush the log

// 3. Sentinel round trip — proves parameters_json actually reached the server.
const logsResult = await requestWith(transport, target, 'get_logs', { filter: sentinel, count: 5 }, { timeoutMs: 15_000 }) as { logs?: { message?: string }[] }
const found = logsResult?.logs?.some((entry) => (entry.message ?? '').includes(sentinel)) ?? false
if (assert(`sentinel round trip via get_logs(filter=${sentinel})`, found, `got ${JSON.stringify(logsResult)?.slice(0, 200)}`)) {
  // count extra sanity
} else failures++

// 4. Hierarchy read.
if (!(await step('list_hierarchy', () =>
  requestCommand(transport, target, 'list_hierarchy', { timeoutMs: 30_000 })))) failures++

// 5. Error path: invalid UCMD must surface the structured errors array (with parse hints).
const badPath = `dsh_plugin_smoke_bad_${token}.ucmd`
writeFileSync(join(projectDir, badPath), 'this is not valid ucmd ;;;\n')
const badResponse = await requestFull(transport, target, makeRequestWith('execute_script', { script_path: badPath }), { timeoutMs: 30_000 })
const badResult = badResponse.success
  ? badResponse.result as { success?: boolean; errors?: { message?: string }[] }
  : undefined
const hasStructuredError = badResult !== undefined && badResult.success === false && Array.isArray(badResult.errors) && badResult.errors.length > 0
if (assert('parse error → structured errors[]', hasStructuredError, `got ${JSON.stringify(badResponse)?.slice(0, 300)}`)) {
  /* pass */
} else failures++
rmSync(join(projectDir, badPath), { force: true }) // failure path leaves the file; clean up host-side

transport.close()
console.log(failures === 0 ? '\nSMOKE PASS' : `\nSMOKE FAIL (${failures} step(s))`)
process.exit(failures === 0 ? 0 : 1)
