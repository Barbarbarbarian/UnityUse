// D11 probe: drive the BUILT plugin (lib/dsh/index.js) against a fake Unity TCP
// server and dump the exact parameters_json each args form produces on the wire.
// Usage: node tests/dsh/args-probe.mjs
import { register } from 'node:module'
import { pathToFileURL } from 'node:url'
import { resolve } from 'node:path'
import { mkdtempSync, mkdirSync, writeFileSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import net from 'node:net'

const root = resolve(import.meta.dirname, '../..')

// Stub @deepseek-ai/dsh-tools: defineTool is identity for this simulation.
const stub = 'export const defineTool = (t) => t'
const hooks = `
export async function resolve(specifier, context, next) {
  if (specifier === '@deepseek-ai/dsh-tools') {
    return { url: 'data:text/javascript,' + encodeURIComponent(${JSON.stringify(stub)}), shortCircuit: true }
  }
  return next(specifier, context)
}
`
register('data:text/javascript,' + encodeURIComponent(hooks), pathToFileURL(root + '/'))
await import('data:text/javascript,') // no-op to settle register

// Fake Unity server: accept one connection, read one frame, echo request id.
const PORT = 46221
const seen = []
const server = net.createServer((socket) => {
  let buf = Buffer.alloc(0)
  socket.on('data', (chunk) => {
    buf = Buffer.concat([buf, chunk])
    while (buf.byteLength >= 4) {
      const len = buf.readInt32LE(0)
      if (buf.byteLength < 4 + len) return
      const body = buf.subarray(4, 4 + len).toString('utf8')
      buf = buf.subarray(4 + len)
      const req = JSON.parse(body)
      seen.push(req)
      const result = { echo: 'ok', got_args_type: typeof req.parameters_json === 'string' ? 'encoded-in-parameters_json' : 'missing' }
      const res = JSON.stringify({ id: req.id, success: true, result })
      const frame = Buffer.alloc(4 + Buffer.byteLength(res))
      frame.writeInt32LE(Buffer.byteLength(res), 0)
      frame.write(res, 4)
      socket.write(frame)
      socket.end()
    }
  })
})
await new Promise((r) => server.listen(PORT, '127.0.0.1', r))

// Probe workspace with a TCP .unityuse/connection
const ws = mkdtempSync(resolve(tmpdir(), 'dsh-args-probe-'))
mkdirSync(resolve(ws, '.unityuse'))
writeFileSync(resolve(ws, '.unityuse/connection'), JSON.stringify({ name: null, host: '127.0.0.1', port: PORT, is_tcp: true }))

const mod = await import(pathToFileURL(resolve(root, 'lib/dsh/index.js')).href)
const tools = {}
const ctx = { tools: { register: (t) => { tools[t.name] = t } } }
mod.apply(ctx)
const tool = tools['unity_use_execute_script']
if (!tool) throw new Error('unity_use_execute_script not registered')

const exec = { agent: { session: { header: { cwd: ws } } }, signal: new AbortController().signal }
const cases = [
  ['object', { script_path: 'Temp/probe.ucmd', args: { a: 7, b: 'hello' } }, '{"script_path":"Temp/probe.ucmd","args":{"a":7,"b":"hello"}}'],
  ['string', { script_path: 'Temp/probe.ucmd', args: '{"a":7,"b":"hello"}' }, '{"script_path":"Temp/probe.ucmd","args":{"a":7,"b":"hello"}}'],
  ['invalid-json-string', { script_path: 'Temp/probe.ucmd', args: '{oops' }, null],
  ['array', { script_path: 'Temp/probe.ucmd', args: [1, 2] }, null],
]
let failures = 0
for (const [label, call, expectedWire] of cases) {
  try {
    const result = await tool.execute(call, exec)
    const last = seen.at(-1)
    const wire = last?.parameters_json
    if (expectedWire === null) {
      failures++
      console.log(`[${label}] UNEXPECTED SUCCESS:`, JSON.stringify(result))
    } else if (wire !== expectedWire) {
      failures++
      console.log(`[${label}] WIRE MISMATCH:\n  want ${expectedWire}\n  got  ${wire}`)
    } else {
      console.log(`[${label}] ok -> ${wire}`)
    }
  } catch (error) {
    if (expectedWire === null) {
      console.log(`[${label}] ok (rejected loudly): ${String(error?.message ?? error).slice(0, 100)}`)
    } else {
      failures++
      console.log(`[${label}] UNEXPECTED THROW:`, String(error?.message ?? error))
    }
  }
}

server.close()
rmSync(ws, { recursive: true, force: true })
if (failures > 0) {
  console.error(`${failures} arg-probe case(s) failed`)
  process.exit(1)
}
console.log('args-probe: all cases passed')
