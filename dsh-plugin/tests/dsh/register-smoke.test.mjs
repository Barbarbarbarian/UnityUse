// Smoke: load the built bundle with a stubbed dsh-tools, register into a fake
// ctx, and assert the full CLI-parity tool surface. No Unity connection needed.
import { register } from 'node:module'
import { pathToFileURL } from 'node:url'
import { resolve } from 'node:path'

const root = resolve(import.meta.dirname, '../..')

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
await import('data:text/javascript,')

const mod = await import(pathToFileURL(resolve(root, 'lib/dsh/index.js')).href)
const tools = []
const ctx = { tools: { register: (t) => tools.push(t) } }
mod.apply(ctx)
console.log(`registered ${tools.length} tools:`)
for (const t of tools) {
  const params = Object.keys(t.parameters ?? {}).filter((k) => k !== 'project')
  console.log(`- ${t.name} (${params.join(', ') || 'no params'})`)
}

const expected = [
  'unity_use_ping', 'unity_use_list_hierarchy', 'unity_use_get_object', 'unity_use_find_objects',
  'unity_use_find_references', 'unity_use_get_logs', 'unity_use_execute_script', 'unity_use_execute_code',
  'unity_use_list_addons', 'unity_use_refresh_assets', 'unity_use_scan_test', 'unity_use_run_tests',
  'unity_use_profile_analyze', 'unity_use_play_mode', 'unity_use_capture_screenshot', 'unity_use_click_ui',
  'unity_use_fill_inputfield', 'unity_use_run_input_script', 'unity_use_get_input_status',
  'unity_use_abort_input', 'unity_use_debug_start', 'unity_use_debug_step', 'unity_use_debug_continue',
  'unity_use_debug_stop', 'unity_use_debug_set_breakpoints', 'unity_use_debug_get_state',
]
const missing = expected.filter((n) => !tools.some((t) => t.name === n))
if (missing.length > 0) { console.error('MISSING:', missing); process.exit(1) }
if (tools.length !== expected.length) { console.error('unexpected extra tools'); process.exit(1) }
for (const t of tools) {
  if (!t.parameters?.project) { console.error(`${t.name}: no project param`); process.exit(1) }
  if (!t.description || t.description.length < 20) { console.error(`${t.name}: weak description`); process.exit(1) }
}
console.log('OK')
