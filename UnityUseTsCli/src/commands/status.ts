/** `status` — one-shot read-only snapshot of the connected instance, or one task by its ID.
 *
 * Read-only by design (never triggers a compile, an import or a refresh), and every
 * section degrades on its own: a section that cannot answer sets its `*_unavailable`
 * field instead of failing the command — status is exactly what an agent calls when
 * it suspects the instance is in a weird state, so it has to stay usable then. */

import { getFlag, parseFlags } from '../args.ts'
import { ExitNow, writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { VERSION } from '../buildInfo.ts'
import { formatDouble } from '../dotnetNumber.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { isFilled, sendToUnity } from './shared.ts'

export const statusCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    // The C# original builds its option sets without the case-insensitive comparer: --TASKS is unknown here
    const parsed = parseFlags(ctx, params, { known: ['--task-id', '--tasks'], bool: ['--tasks'], ignoreCase: false })
    if (parsed === undefined) return

    const taskId = getFlag(parsed, '--task-id') ?? null
    const listTasks = parsed.flags.has('--tasks')
    if (parsed.positionals.length > 0 || (taskId !== null && listTasks)) {
      writeError(ctx, 'Usage: status [--task-id ID | --tasks]', 'cli')
      return
    }
    if (taskId !== null && taskId.length === 0) {
      writeError(ctx, '--task-id requires a non-empty Task ID', 'cli')
      return
    }

    let parameters: object | null = null
    if (taskId !== null) parameters = { task_id: taskId }
    else if (listTasks) parameters = { tasks: true }

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(ctx, connection, 'status', parameters)
      if (response === null) return
      try {
        // NU-192: on a real skew, append cli_version / version_skew to the --json
        // document — same version / not comparable keep zero new output (mirrors
        // the C# engine, byte-identical via the same string splice)
        if (ctx.jsonMode) {
          const injected = injectVersionSkew(response)
          if (injected !== null) {
            ctx.out(injected)
            return
          }
        }
        if (emitRawJson(ctx, response)) return
        if (processResponse(ctx, response)) return

        const result = JsonElement.parse(response).get('result')
        if (result.kind === 'object') renderStatus(ctx, result)
        else ctx.out(response)
      } catch (error) {
        if (error instanceof ExitNow) throw error
        // Whatever went wrong while reading it, the response itself is the only text left to trust
        ctx.out(response)
      }
    })
  },
}

/** NU-192: the --json skew annotation. Only on a successful editor response whose
 * package_version differs from this CLI's VERSION: append cli_version and
 * version_skew to the root object. Same splice as the C# engine (space after the
 * colon — the golden normalization matches that shape); anything unexpected
 * returns null and the response flows through the normal paths. */
function injectVersionSkew(response: string): string | null {
  try {
    const root = JsonElement.parse(response)
    if (root.get('success').kind !== 'true') return null
    const pkg = root.get('result').get('editor').get('package_version')
    if (pkg.kind !== 'string') return null
    const value = pkg.getString()
    if (value.length === 0 || value === VERSION) return null
    const trimmed = response.trimEnd()
    if (!trimmed.endsWith('}')) return null
    return trimmed.slice(0, -1) + `, "cli_version": "${VERSION}", "version_skew": true}`
  } catch {
    return null
  }
}

function renderStatus(ctx: RunContext, r: JsonElement): void {
  const task = r.get('task')
  if (task.kind === 'object') {
    renderTask(ctx, task)
    return
  }
  const tasks = r.get('tasks')
  if (tasks.kind === 'array') {
    for (const item of tasks.items()) renderTask(ctx, item)
    if (tasks.length === 0) ctx.out('No active or recent tasks.')
    return
  }
  if (r.get('found').kind === 'false') {
    ctx.out('Task not found or no longer retained.')
    return
  }

  // The Player variant: identity lives under "player", and the sections differ by platform
  const player = r.get('player')
  if (player.kind === 'object') {
    renderPlayerStatus(ctx, player, r)
    printUsl(ctx, r)
    return
  }

  const editor = r.get('editor')
  if (editor.kind === 'object') {
    ctx.out('== editor ==')
    writeLineStr(ctx, editor, 'unity_version', 'unity')
    writeLineStr(ctx, editor, 'current_scene', 'scene')
    writeLineStr(ctx, editor, 'render_pipeline', 'pipeline')
    writeLineStr(ctx, editor, 'project_path', 'project')
    writeLineStr(ctx, editor, 'editor_interaction_mode', 'interaction_mode')
    writeLineBool(ctx, editor, 'run_in_background', 'run_in_background')
    writeLineBool(ctx, editor, 'is_playing', 'playing')
    const isLink = editor.get('package_is_link')
    if (isLink.kind === 'true' || isLink.kind === 'false') {
      const path = stringProperty(editor, 'package_path')
      // The package version beside the CLI's `version`: a CLI newer than the package in the project shows at once
      const version = stringProperty(editor, 'package_version')
      const pkgVersion = isFilled(version) ? ` v${version}` : ''
      ctx.out(
        `package: ${isLink.kind === 'true' ? 'link (junction/symlink)' : 'plain import'}`
        + `${path !== null ? ` at ${path}` : ''}${pkgVersion}`,
      )
      // NU-192: skew is the first suspect behind "new command missing / new hint absent /
      // protocol behaving differently" — agents do not diff numbers on their own
      if (isFilled(version) && version !== VERSION) {
        ctx.out(`version skew: CLI ${VERSION} vs package ${version} — align by updating the older side (CLI: release page; package: UPM/archive)`)
      }
    }
  }

  ctx.out('== play ==')
  writeLineBool(ctx, r, 'is_paused', 'paused')
  writeLineBool(ctx, r, 'is_updating', 'updating')

  const compileUnavailable = r.get('compile_unavailable')
  const compile = r.get('compile')
  if (compileUnavailable.kind === 'string') {
    ctx.out('== compile ==')
    ctx.out(`unavailable: ${compileUnavailable.getString()}`)
  } else if (compile.kind === 'object') {
    ctx.out('== compile ==')
    writeLineStr(ctx, compile, 'state', 'state')
    const note = compile.get('note')
    if (note.kind === 'string') ctx.out(note.getString())
    printList(ctx, compile, 'stale_assemblies', 'stale')
    printList(ctx, compile, 'never_assemblies', 'never')
    printList(ctx, compile, 'failed_assemblies', 'failed')
    printList(ctx, compile, 'blocked_assemblies', 'blocked (not compiled this round — upstream failed, fix the failed ones first)')
    writeLineStr(ctx, compile, 'first_error', 'first_error')
  }
  writeLineBool(ctx, r, 'compile_requested', 'compile_requested')
  writeLineBool(ctx, r, 'compile_settling', 'compile_settling')
  printUsl(ctx, r)
}

function renderTask(ctx: RunContext, task: JsonElement): void {
  writeLineStr(ctx, task, 'task_id', 'task')
  writeLineStr(ctx, task, 'kind', 'kind')
  writeLineStr(ctx, task, 'status', 'status')
  writeLineStr(ctx, task, 'phase', 'phase')
  writeLineStr(ctx, task, 'scheduled_at', 'scheduled')
  writeLineStr(ctx, task, 'started_at', 'started')
  writeLineStr(ctx, task, 'completed_at', 'completed')
  const result = task.get('result')
  if (result.kind !== 'undefined' && result.kind !== 'null') ctx.out(`result: ${result.raw}`)
  const error = task.get('error')
  if (error.kind === 'object') ctx.out(`error: ${error.raw}`)
}

function renderPlayerStatus(ctx: RunContext, pl: JsonElement, r: JsonElement): void {
  ctx.out('== player ==')
  writeLineStr(ctx, pl, 'product_name', 'product')
  writeLineStr(ctx, pl, 'unity_version', 'unity')
  writeLineStr(ctx, pl, 'current_scene', 'scene')
  writeLineStr(ctx, pl, 'project_path', 'build')
  writeLineStr(ctx, pl, 'log_file_path', 'log')
  writeLineBool(ctx, pl, 'run_in_background', 'run_in_background')
  writeLineBool(ctx, pl, 'is_playing', 'playing')
  ctx.out('== device ==')
  writeLineStr(ctx, r, 'platform', 'platform')
  writeLineStr(ctx, r, 'device_model', 'device')
  writeLineStr(ctx, r, 'device_name', 'name')
  writeLineStr(ctx, r, 'operating_system', 'os')
  writeLineStr(ctx, r, 'screen_resolution', 'screen')
  ctx.out('== liveness ==')
  const up = r.get('uptime_seconds')
  if (up.kind === 'number') ctx.out(`uptime_seconds: ${formatDouble(up.getDouble())}`)
  writeLineBool(ctx, r, 'is_focused', 'focused')
  writeLineStr(ctx, r, 'persistent_data_path', 'persistent_data')
}

function printUsl(ctx: RunContext, r: JsonElement): void {
  ctx.out('== usl ==')
  const unavailable = r.get('usl_unavailable')
  if (unavailable.kind === 'string') {
    ctx.out(`unavailable: ${unavailable.getString()}`)
    return
  }
  const usl = r.get('usl')
  if (usl.kind !== 'object') return
  writeLineStr(ctx, usl, 'status', 'status')
  writeLineStr(ctx, usl, 'task_id', 'task')
  writeLineStr(ctx, usl, 'finished_reason', 'finished_reason')
  writeLineStr(ctx, usl, 'script_path', 'script')
  const line = usl.get('current_line')
  const total = usl.get('total_lines')
  if (line.kind === 'number' && total.kind === 'number') ctx.out(`line: ${line.getInt32()}/${total.getInt32()}`)
  const error = usl.get('error')
  if (error.kind === 'object') {
    const message = stringProperty(error, 'message')
    if (message !== null) ctx.out(`error: ${message}`)
  }
}

/** `label: value` — only for a non-empty string (empty fields such as first_error make noise, not information). */
function writeLineStr(ctx: RunContext, e: JsonElement, prop: string, label: string): void {
  const value = e.get(prop)
  if (value.kind !== 'string') return
  const text = value.getString()
  if (text.length > 0) ctx.out(`${label}: ${text}`)
}

/** `label: True|False` — C# prints a boolean capitalized. */
function writeLineBool(ctx: RunContext, e: JsonElement, prop: string, label: string): void {
  const value = e.get(prop)
  if (value.kind === 'true' || value.kind === 'false') ctx.out(`${label}: ${value.kind === 'true' ? 'True' : 'False'}`)
}

/** `label: a, b, c` for a non-empty array of strings. */
function printList(ctx: RunContext, e: JsonElement, prop: string, label: string): void {
  const value = e.get(prop)
  if (value.kind !== 'array' || value.length === 0) return
  ctx.out(`${label}: ${value.items().map((item) => item.readString() ?? '').join(', ')}`)
}
