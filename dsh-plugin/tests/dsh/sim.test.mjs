import { register } from 'node:module'
import { pathToFileURL } from 'node:url'
import { resolve } from 'node:path'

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

const mod = await import(pathToFileURL(resolve(root, 'lib/dsh/index.js')).href)
let tool
const ctx = { tools: { register: (t) => { tool = t } } }
mod.apply(ctx)
if (!tool) throw new Error('tool not registered')
console.log('registered:', tool.name)

for (const label of ['session-cwd', 'no-agent']) {
  const exec = label === 'session-cwd'
    ? { agent: { session: { header: { cwd: resolve(root, 'tests/dsh/test-workspace') } } }, signal: new AbortController().signal }
    : { signal: new AbortController().signal }
  try {
    const result = await tool.execute({ count: 1, filter: 'DSH-PLUGIN-TEST' }, exec)
    console.log(`[${label}] RESULT:`, JSON.stringify(result))
  } catch (error) {
    console.log(`[${label}] THREW:`, String(error?.message ?? error))
  }
}
