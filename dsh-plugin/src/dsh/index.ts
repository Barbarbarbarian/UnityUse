/** Cordis plugin: NovaUnityUse tools for the DeepSeek Harness.
 *
 * Thin shell over `src/core/`: every tool is a stateless UnityUse request
 * (connect → send → receive → close), same contract as the CLI. No protocol
 * logic lives here; no DSH types live in `core/`.
 *
 * The tool surface mirrors the CLI/pipe command set: every pipe command
 * becomes one host tool whose parameters are forwarded verbatim — the wire
 * layer already speaks snake_case, so no name translation happens here.
 *
 * Install: `dsh plugin --profile <name> add <path-to-this-directory>`
 * (requires pnpm; the profile then lists this package in `dsh.profile.bundles`).
 */

import { readFileSync, readdirSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { isAbsolute, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import type { Context } from '@deepseek-ai/cordis'
import type { ToolExecution, ParameterPropertySpec } from '@deepseek-ai/dsh-tools'
import { defineTool } from '@deepseek-ai/dsh-tools'
import type { JsonValue } from '@deepseek-ai/dsh-util-values'
import { requestWith } from '../core/client.ts'
import { UnityUseError } from '../core/envelope.ts'
import type { ConnectionTarget, ConnectionFile } from '../core/connection.ts'
import { parseConnectionFile, toTarget, resolveProjectPipe, stripHashSuffix } from '../core/connection.ts'
import { NetTransport } from '../node/transport.ts'

export const name = 'novaunity-dsh-plugin'
export const inject = ['tools']

/** Resolve the Unity target for a tool call: explicit `project` param, else
 * `.unityuse/connection` under the calling session's workspace (host process
 * cwd only as a last resort — the server launch directory is not the user's), else a structured error. */
function resolveTarget(project: string | undefined, exec: ToolExecution): ConnectionTarget {
  if (project !== undefined && project !== '') {
    // 完整管道名直接用；裸项目名经扫描消歧——2026-10-27 哈希命名后按名构造
    // `unity_use_<name>` 不再可靠（同名工程并开时管道名带路径哈希后缀）
    if (project.startsWith('unity_use_')) return { kind: 'pipe', name: project }
    const { pipes } = scanPipes(undefined)
    try {
      return resolveProjectPipe(project, pipes)
    } catch (error) {
      throw new UnityUseError('cli', error instanceof Error ? error.message : String(error))
    }
  }
  const base = exec.agent?.session.header.cwd
  const candidates = base !== undefined && isAbsolute(base)
    ? [join(base, '.unityuse/connection'), '.unityuse/connection']
    : ['.unityuse/connection']
  let file: ConnectionFile | undefined
  let lastError: unknown
  for (const candidate of candidates) {
    try {
      file = parseConnectionFile(readFileSync(candidate, 'utf-8'))
      lastError = undefined
    } catch (error) {
      file = undefined
      lastError = error
    }
    if (file !== undefined) break
  }
  const target = file === undefined ? undefined : toTarget(file)
  if (target === undefined) {
    const detail = lastError instanceof Error ? ` [last error: ${String(lastError)}; base=${base ?? 'none'}; cwd=${process.cwd()}]` : ''
    throw new UnityUseError(
      'cli',
      'no Unity target: pass "project", or create .unityuse/connection in the working directory (see UnityUseCli docs)' + detail,
    )
  }
  return target
}

function json(value: unknown): JsonValue {
  return JSON.parse(JSON.stringify(value ?? null)) as JsonValue
}

/** One Unity command round trip on a fresh connection (mirrors the CLI lifecycle). */
type Caller = (command: string, parameters?: object, timeoutMs?: number) => Promise<unknown>

function callerFor(target: ConnectionTarget, exec: ToolExecution): Caller {
  return (command, parameters = {}, timeoutMs) => {
    const transport = new NetTransport()
    return requestWith(transport, target, command, parameters, {
      signal: exec.signal,
      ...(timeoutMs !== undefined ? { timeoutMs } : {}),
    }).finally(() => transport.close())
  }
}

/** Abort-aware sleep for client-side wait loops. */
function sleep(ms: number, signal: AbortSignal | undefined): Promise<void> {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(resolve, ms)
    signal?.addEventListener('abort', () => {
      clearTimeout(timer)
      reject(new UnityUseError('cli', 'wait cancelled'))
    }, { once: true })
  })
}

/** Poll status(task_id) with fresh caller connections until the Task is terminal.
 * Returns the Task record, { status: 'not_found' }, or null on wait timeout. */
async function waitTask(
  call: Caller,
  exec: ToolExecution,
  taskId: string,
  timeoutMs: number,
): Promise<Record<string, unknown> | null> {
  const deadline = Date.now() + timeoutMs
  while (Date.now() < deadline) {
    await sleep(500, exec.signal)
    const status = await call('status', { task_id: taskId }, 15_000)
    if (!isRecord(status)) continue
    if (status.found === false) return { status: 'not_found' }
    const task = isRecord(status.task) ? status.task : null
    const taskStatus = task && typeof task.status === 'string' ? task.status : ''
    if (taskStatus === 'completed' || taskStatus === 'failed' || taskStatus === 'cancelled') return task
  }
  return null
}

/** Strip undefined values and client-side-only keys — the server treats absent
 * keys as "use default"; `wait`/`wait_timeout_sec`/`timeout_sec` are implemented
 * here, not in Unity (their DTOs have no such fields) — EXCEPT run_usl, whose
 * wire DTO genuinely carries timeout_sec (Unity-side script execution timeout):
 * callers must pass keepTimeoutSec=true or the parameter is silently dropped. */
function payload(args: Record<string, unknown>, keepTimeoutSec = false): Record<string, unknown> {
  const out: Record<string, unknown> = {}
  for (const [key, value] of Object.entries(args)) {
    if (key === 'project' || key === 'wait' || key === 'wait_timeout_sec' || (key === 'timeout_sec' && !keepTimeoutSec) || value === undefined) continue
    out[key] = key === 'args' ? normalizeArgs(value) : value
  }
  return out
}

/** Client-side per-call wait override (CLI `--timeout=SEC` parity): seconds,
 * integer 1-3600. Validated loudly — the editor BLOCKS while a script runs, so
 * the value only extends how long this side waits (longer jobs belong in
 * package Editor code + log-marker polling). Returns undefined when absent. */
function takeTimeoutMs(args: Record<string, unknown>): number | undefined {
  const raw = args['timeout_sec']
  if (raw === undefined) return undefined
  const sec = Number(raw)
  if (!Number.isInteger(sec) || sec < 1 || sec > 3600) {
    throw new UnityUseError('cli',
      `timeout_sec must be an integer 1-3600 (seconds), got ${String(raw)}. The editor blocks while a script runs — this only extends the client wait; for longer jobs sink the async work into package Editor code and poll a log marker.`)
  }
  return sec * 1000
}

/** `args` is declared `type: 'json'`, which compiles to an unconstrained schema —
 * models routinely emit the JSON object as a STRING under it. The Unity handler
 * wants the object form; silently forwarding the string made every injection
 * fall back to @param defaults (D11). Parse strings here; anything that is not
 * an object (or a string encoding one) is a caller error, surfaced loudly. */
function normalizeArgs(value: unknown): unknown {
  if (typeof value !== 'string') {
    if (typeof value === 'object' && value !== null && !Array.isArray(value)) return value
    throw new UnityUseError('cli', `args must be a JSON object (got ${Array.isArray(value) ? 'array' : typeof value})`)
  }
  let parsed: unknown
  try {
    parsed = JSON.parse(value)
  } catch (error) {
    throw new UnityUseError('cli', `args is a string but not valid JSON: ${error instanceof Error ? error.message : String(error)}`)
  }
  if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) {
    throw new UnityUseError('cli', `args must be a JSON object when string-encoded (got ${Array.isArray(parsed) ? 'array' : typeof parsed})`)
  }
  return parsed
}

// ---------------------------------------------------------------------------
// Declarative tool table
// ---------------------------------------------------------------------------

type ParamSpec = ParameterPropertySpec

interface ToolSpec {
  name: string
  command: string
  description: string
  params?: Record<string, ParamSpec>
  timeoutMs?: number
  /** Client-side post-processing (wait loops); returns the final tool result. */
  run?: (args: Record<string, unknown>, call: Caller, exec: ToolExecution) => Promise<unknown>
}

const PROJECT_PARAM: ParamSpec = {
  type: 'string',
  description: 'Unity project name when no .unityuse/connection exists in cwd.',
}

/** Shared per-tool `project` param + the standard forward body. */
function forward(spec: ToolSpec): ToolSpec & { params: Record<string, ParamSpec> } {
  const params: Record<string, ParamSpec> = { project: PROJECT_PARAM, ...spec.params }
  const base = { ...spec, params }
  if (base.run !== undefined) return base
  return {
    ...base,
    run: (args, call) => call(spec.command, payload(args), spec.timeoutMs),
  }
}

const SPECS: ToolSpec[] = [
  // --- status -------------------------------------------------------------
  {
    name: 'unity_use_ping',
    command: 'ping',
    description: 'Ping the connected Unity Editor/Player: project name, Unity version, play state. '
      + 'Cheapest health check and the source of `is_playing` for play_mode wait polling.',
  },

  // --- scene --------------------------------------------------------------
  {
    name: 'unity_use_list_hierarchy',
    command: 'list_hierarchy',
    description: 'List the Unity scene (or Prefab asset) hierarchy under a path. '
      + '`children_truncated: true` means depth-cut (increase depth); child_count without it means '
      + 'children were filtered out by include_inactive/scripts_only.',
    params: {
      path: { type: 'string', description: 'Scene object path (default "/"; supports scene:<name>/... and scene:DontDestroyOnLoad).' },
      instance_id: { type: 'number', description: 'Locate by Unity InstanceId (wins over path).' },
      depth: { type: 'number', description: 'Recursion depth, default 1, -1 unlimited.' },
      include_inactive: { type: 'boolean', description: 'Include inactive objects (default true).' },
      asset_path: { type: 'string', description: "Prefab asset path (e.g. 'Assets/Prefabs/Player.prefab') to list its subtree. Editor only." },
      scripts_only: { type: 'boolean', description: 'Only objects with MonoBehaviour scripts; component list becomes script names + enabled.' },
      include_prefab_info: { type: 'boolean', description: 'Annotate prefab instance info per node. Editor only.' },
    },
  },
  {
    name: 'unity_use_get_object',
    command: 'get_object',
    description: 'Get one GameObject/Prefab with full component details, structured property entries '
      + 'and screen geometry fields. Provide scene_path, instance_id or asset_path (that priority). '
      + 'children_truncated means "use list_hierarchy or children:true to drill down".',
    params: {
      scene_path: { type: 'string', description: "Scene object path, e.g. 'Main Camera' or 'Parent/Child' (supports scene: prefix)." },
      instance_id: { type: 'number', description: 'Unity InstanceId.' },
      asset_path: { type: 'string', description: "Prefab asset path, e.g. 'Assets/Prefabs/Player.prefab'." },
      include_prefab_info: { type: 'boolean', description: 'Fill prefab instance fields (is_prefab_instance, prefab_asset_path, ...). Editor only.' },
      include_prefab_overrides: { type: 'boolean', description: 'Expand prefab override details (implies include_prefab_info). Editor only.' },
      children: { type: 'boolean', description: 'Add a children_summary stub page (100 max) for navigation.' },
      props: { type: 'array', items: { type: 'string' }, description: 'Field-name filter — only matching fields are returned (Editor only). Unmatched names come back in `missing`.' },
    },
  },
  {
    name: 'unity_use_find_objects',
    command: 'find_objects',
    description: 'Search scene objects by name (substring or regex) and/or component type, optionally '
      + 'scoped under a root object. Covers all loaded scenes plus DontDestroyOnLoad. '
      + 'At least one of query/type is required.',
    params: {
      query: { type: 'string', description: 'Name substring, or regex when use_regex=true.' },
      use_regex: { type: 'boolean', description: 'Treat query as a regex.' },
      type: { type: 'string', description: "Component type name, e.g. 'Rigidbody' or a MonoBehaviour class name (full name avoids ambiguity)." },
      path: { type: 'string', description: 'Search root path — only that subtree.' },
      instance_id: { type: 'number', description: 'Search root InstanceId (wins over path).' },
      include_inactive: { type: 'boolean', description: 'Include inactive objects (default true).' },
      max_results: { type: 'number', description: 'Cap on results (default 100).' },
    },
  },
  {
    name: 'unity_use_find_references',
    command: 'find_references',
    description: 'Find scene objects referencing a target GameObject or any of its components '
      + '(SerializedProperty walk — Editor only). Give target_path or target_instance_id.',
    params: {
      target_path: { type: 'string', description: 'Target object path.' },
      target_instance_id: { type: 'number', description: 'Target InstanceId (wins over target_path).' },
      max_results: { type: 'number', description: 'Cap on results (default 50).' },
    },
  },

  // --- logs ----------------------------------------------------------------
  {
    name: 'unity_use_get_logs',
    command: 'get_logs',
    description: 'Read Unity console logs (ring buffer, 4000 entries, returned newest-first — every '
      + 'entry carries a timestamp). level filter values are '
      + 'all/error/warning/log (error matches LogError + uncaught exceptions + failed assertions — '
      + 'everything Unity Console counts as errors, so an empty error result means the red counter is zero). '
      + 'filter/exclude are case-insensitive regexes; `since` takes an ISO '
      + 'the envelope timestamp of any response to slice only new entries (every response is a re-entry anchor). '
      + 'Single-call cap 500; total_matches/truncated describe what the buffer still holds.',
    params: {
      level: { type: 'string', enum: ['all', 'error', 'warning', 'log'], description: 'Log level filter — a single value: all (default) / error (matches Error + Exception + Assert, Console red-count semantics) / warning / log (no OR-combination).' },
      filter: { type: 'string', description: 'Regex the message must match (case-insensitive).' },
      exclude: { type: 'string', description: 'Regex to drop matching messages (noise suppression).' },
      since: { type: 'string', description: 'ISO 8601 timestamp — only logs after it. Invalid format errors, never silently ignored.' },
      count: { type: 'number', description: 'Max entries to return (default 50, cap 500).' },
    },
    timeoutMs: 15_000,
  },

  // --- scripts ---------------------------------------------------------------
  {
    name: 'unity_use_execute_script',
    command: 'execute_script',
    description: 'Execute a UCMD script file in the connected Unity Editor/Player through NovaUnityUse. '
      + 'FILE-FORM ONLY on the Editor side: write the .ucmd file into the Unity project first '
      + '(with your own file tools), then pass its project-root-relative path as script_path '
      + '(auto-appends .ucmd; absolute paths must stay inside the project). Prefer '
      + 'delete_on_success:true for temp scripts. The response carries data.return_value and '
      + 'data.output (verified live 2026-10); also Debug.Log inside the script for the console trail. '
      + 'For short one-off probes prefer unity_use_execute_code (no file round trip). '
      + 'Domain-reloading operations inside the script (isPlaying toggle, AssetDatabase import/save) '
      + 'abort the call — use unity_use_play_mode / unity_use_refresh_assets instead.',
    params: {
      script_path: { type: 'string', required: true, description: 'Project-root-relative .ucmd path (or absolute inside the project).' },
      delete_on_success: { type: 'boolean', description: 'Delete the script file after successful execution (*.ucmd only).' },
      context_object_path: { type: 'string', description: 'Scene path of an object exposed to the script as context.' },
      args: { type: 'json', description: 'Parameter injection — keys must be declared by the script\'s @param metadata.' },
      timeout_sec: { type: 'number', description: 'Client-side wait in seconds, integer 1-3600. Wire-side default 30s; absent, this plugin waits 60s. The editor BLOCKS while the script runs — this only extends the client wait; longer jobs belong in package Editor code + log-marker polling.' },
    },
    run: (args, call) => call('execute_script', payload(args), takeTimeoutMs(args)),
  },
  {
    name: 'unity_use_execute_code',
    command: 'execute_code',
    description: 'Execute inline UCMD code — same executor/semantics as execute_script but without the '
      + 'file round trip (error line numbers are relative to the passed code). Ideal for 1-3 line probes. '
      + 'On failure the code is dumped to Temp/last_error_code.ucmd (hint in llm_hints) so you can fix '
      + 'and re-run via execute_script. Length boundary (NU-155): anything beyond a few dozen lines belongs '
      + 'in a .ucmd file run via execute_script — retries re-send only the path, not the whole code '
      + '(a large inline blob is re-billed in full as output tokens on every retry). Same domain-reload caveat as execute_script.',
    params: {
      code: { type: 'string', required: true, description: 'UCMD source (strict semicolons; UnityEngine imported + UnityEditor under the Editor; System.* needs explicit using, e.g. using System.Linq;).' },
      context_object_path: { type: 'string', description: 'Scene path of an object exposed to the script as context.' },
      args: { type: 'json', description: 'Parameter injection — keys must be declared by @param metadata.' },
      timeout_sec: { type: 'number', description: 'Client-side wait in seconds, integer 1-3600. Wire-side default 30s; absent, this plugin waits 60s. The editor BLOCKS while the script runs — this only extends the client wait; longer jobs belong in package Editor code + log-marker polling.' },
    },
    run: (args, call) => call('execute_code', payload(args), takeTimeoutMs(args)),
  },
  {
    name: 'unity_use_list_addons',
    command: 'list_addons',
    description: 'List the project\'s reusable addons (.ucmd scripts with @name/@param metadata), '
      + 'including structured parameter definitions for building execute_script args.',
    params: {
      query: { type: 'string', description: 'Case-insensitive filter on name/description/category.' },
    },
  },
  {
    name: 'unity_use_refresh_assets',
    command: 'refresh_assets',
    description: 'Force an AssetDatabase refresh (triggers compilation); returns a task_id, timestamp, '
      + 'and PRE-REFRESH script_compile verdict. In Play it first waits for EnteredEditMode and does not '
      + 'resume Play. Wait for "task completed id=<task_id>" since the envelope timestamp; completion '
      + 'carries the final post-state and play_mode_before/action/after. Editor only.',
  },
  {
    name: 'unity_use_status',
    command: 'status',
    description: 'One-shot READ-ONLY instance snapshot: identity + play/compile (Editor) or '
      + 'device/liveness (Player: platform / device / uptime_seconds / is_focused / '
      + 'persistent_data_path / screen) + USL (per-section degradation). USL state for both '
      + 'platforms lives in the usl section. task_id queries one Task; tasks=true lists active/recent '
      + 'Tasks (Editor persists across domain reloads; Player is process-memory).',
    params: {
      task_id: { type: 'string', description: 'Task ID returned by an asynchronous command.' },
      tasks: { type: 'boolean', description: 'List active and recent Tasks.' },
    },
  },

  // --- tests / profiler ------------------------------------------------------
  {
    name: 'unity_use_scan_tests',
    command: 'scan_test',
    description: 'Scan NUnit tests (assemblies→fixtures→cases). ASYNC STUB: returns task_id immediately; '
      + 'wait for "task completed id=<task_id>" / query status(task_id). The legacy scan_test finished '
      + 'marker still carries the full tree. Editor only. Result full_names feed run_tests filters.',
    params: {
      test_mode: { type: 'string', enum: ['edit', 'play', 'both'], description: 'Scan mode (default edit).' },
      assembly_name: { type: 'string', description: 'Assembly filter (no .dll suffix).' },
      category_name: { type: 'string', description: 'NUnit Category filter.' },
    },
  },
  {
    name: 'unity_use_run_tests',
    command: 'run_tests',
    description: 'Run EditMode NUnit tests (PlayMode unsupported). ASYNC STUB: returns task_id; wait for '
      + '"task completed id=<task_id>" / query status(task_id). NUnit test failures still complete the Task; '
      + 'infrastructure failures terminate as failed. The legacy run_tests finished marker carries full failures. ',
    params: {
      test_mode: { type: 'string', enum: ['edit'], description: 'Only edit is supported.' },
      assembly_name: { type: 'string', description: 'Assembly filter.' },
      fixture_name: { type: 'string', description: 'Fixture full name filter.' },
      test_name: { type: 'string', description: 'Test full name filter.' },
      category_name: { type: 'string', description: 'NUnit Category filter.' },
      force: { type: 'boolean', description: 'Skip the dll-freshness guard (default refuses stale-dll runs — pass only to knowingly accept stale results).' },
      include_tool_tests: { type: 'boolean', description: 'Include the UnityUse tool package own test assemblies (default false — excluded unless asked).' },
    },
  },
  {
    name: 'unity_use_profile_analyze',
    command: 'profile_analyze',
    description: 'Read the Unity Profiler buffer and attribute the worst frames (hot path, self-time '
      + 'board, GC board, user markers, frame-joined logs). SEMI-AUTOMATIC: recording is human-driven — '
      + 'with no frame data, ask the user to record in the Profiler window first. Editor only. '
      + 'dump_path writes a deep-read text report inside the project for grep/segmented reading.',
    params: {
      frames: { type: 'number', description: 'Scan the most recent N frames (default 120, cap 300).' },
      top: { type: 'number', description: 'Detail the worst N frames (default 3, cap 5).' },
      dump_path: { type: 'string', description: '"auto" or a project-root-relative path for the full text report.' },
    },
  },

  // --- mode & UI interaction ---------------------------------------------------
  {
    name: 'unity_use_play_mode',
    command: 'play_mode',
    description: 'Enter/exit Play mode (Editor only). Responds first, switches next frame (domain reload '
      + 'briefly drops the pipe — the client retries). The response carries a task_id; wait=true polls '
      + 'status(task_id) until this Task reaches completed/failed/cancelled. NEVER toggle isPlaying inside '
      + 'execute_script (aborts the call).',
    params: {
      action: { type: 'string', enum: ['enter', 'exit', 'toggle'], description: 'Default toggle.' },
      wait: { type: 'boolean', description: 'Block until the switch Task is terminal (default false).' },
      wait_timeout_sec: { type: 'number', description: 'Wait budget in seconds (default 120).' },
    },
    run: async (args, call, exec) => {
      const result = await call('play_mode', payload(args))
      if (args.wait !== true || !isRecord(result) || typeof result.task_id !== 'string') return result
      const budget = (typeof args.wait_timeout_sec === 'number' ? args.wait_timeout_sec : 120) * 1000
      const task = await waitTask(call, exec, result.task_id, budget)
      if (task) return { play_mode: result, task, waited: task.status !== 'not_found' }
      return { play_mode: result, waited: false, timeout: true }
    },
  },
  {
    name: 'unity_use_capture_screenshot',
    command: 'capture_screenshot',
    description: 'Capture the Scene or Game view to a PNG. Asynchronous captures return task_id + file_path; '
      + 'query status(task_id) or watch "task completed id=<task_id>" for the authoritative file state. '
      + 'grid/at_x/at_y are grounding aids: draw a labeled grid or a crosshair to verify predicted screen '
      + 'coords (bottom-left origin) before click_ui.',
    params: {
      view: { type: 'string', enum: ['scene', 'game'], description: 'View to capture (default scene; Runtime only game).' },
      target_path: { type: 'string', description: 'Aim the Scene camera at this object first (Scene view only).' },
      target_instance_id: { type: 'number', description: 'Aim target by InstanceId (Scene view only).' },
      output_path: { type: 'string', description: 'Save path (default project Temp dir).' },
      grid: { type: 'number', description: 'Grounding grid spacing in pixels (Game view only).' },
      at_x: { type: 'number', description: 'Crosshair x in screen pixels, bottom-left origin (Game view only).' },
      at_y: { type: 'number', description: 'Crosshair y in screen pixels, bottom-left origin (Game view only).' },
    },
  },
  {
    name: 'unity_use_click_ui',
    command: 'click_ui',
    description: 'Click a uGUI element via ExecuteEvents dispatch (button left/right/middle). Target by '
      + 'path, instance_id, or x/y screen coords (coords need raycast → play mode only). Raycast '
      + 'validation reports occlusion; require_hit fails on occlusion. Edit mode: dispatch works, '
      + 'raycast validation is skipped. Does NOT drive code polling Input.mousePosition (use input scripts).',
    params: {
      path: { type: 'string', description: 'Target path (unified addressing, supports scene: prefix and @Path ±dx,dy).' },
      instance_id: { type: 'number', description: 'Target InstanceId.' },
      x: { type: 'number', description: 'Screen x (with y; bottom-left origin).' },
      y: { type: 'number', description: 'Screen y (with x).' },
      button: { type: 'string', enum: ['left', 'right', 'middle'], description: 'Default left.' },
      no_raycast: { type: 'boolean', description: 'Skip raycast validation, pure dispatch.' },
      require_hit: { type: 'boolean', description: 'Fail when the raycast does not hit the target.' },
      real: { type: 'boolean', description: 'Injected-backend quick click: one USL Task spanning 2 frames; response carries task_id.' },
    },
  },
  {
    name: 'unity_use_fill_input_field',
    command: 'fill_inputfield',
    description: 'Set an input field\'s text (TMP and legacy). ARRANGE semantics: bypasses validators and '
      + 'length limits (they live in the keyboard path) — for pre-seeded state, not for testing input '
      + 'handling (use input scripts). Fires onValueChanged only; submit=true also fires onEndEdit/onSubmit '
      + '(needed when the game commits on end-edit). Same value = no events. Undo recorded in Editor.',
    params: {
      path: { type: 'string', description: 'Target path (unified addressing).' },
      instance_id: { type: 'number', description: 'Target InstanceId.' },
      value: { type: 'string', required: true, description: 'Text to write.' },
      submit: { type: 'boolean', description: 'Also fire onEndEdit/onSubmit (default false).' },
    },
  },

  // --- sequence scripts (USL) ---------------------------------------------------
  {
    name: 'unity_use_run_usl',
    command: 'run_usl',
    description: 'Submit a USL sequence script (timeline of move/click/drag/type/key/wait verbs plus action verbs log/pause_editor/stop_play/screenshot/profiler_record/profiler_stop and the wait-until-true UCMD-expression predicate, one line '
      + 'per frame — see Docs/USL.md). Pass script_path (project-relative .usl file) or inline '
      + 'code. Parse errors return ALL errors without starting. Single flight: one script at a time; one accepted '
      + 'run = one task_id (repeat and steps never create sub-Tasks). wait=true polls status(task_id) until '
      + 'completed/failed/cancelled. pause_on_finish defaults true (Editor play mode pauses after the script).',
    params: {
      script_path: { type: 'string', description: '.usl file path (absolute/project-root/auto .usl suffix).' },
      code: { type: 'string', description: 'Inline USL source (mutually exclusive with script_path).' },
      timeout_sec: { type: 'number', description: 'Script execution timeout in seconds (wire-side default 60 — passed through to Unity, unlike execute_* where it is client-wait only). Cap 3600.' },
      wait: { type: 'boolean', description: 'Block until terminal state (default false).' },
      wait_timeout_sec: { type: 'number', description: 'Wait budget in seconds (default 120).' },
      delete_on_success: { type: 'boolean', description: 'Delete the .usl file after success.' },
      pause_on_finish: { type: 'boolean', description: 'Pause the Editor after finishing in play mode (default true).' },
      backend: { type: 'string', enum: ['auto', 'dispatch', 'injected'], description: 'Input backend (default auto).' },
    },
    run: async (args, call, exec) => {
      const result = await call('run_usl', payload(args, true))
      if (args.wait !== true || !isRecord(result) || typeof result.task_id !== 'string') return result
      const budget = (typeof args.wait_timeout_sec === 'number' ? args.wait_timeout_sec : 120) * 1000
      const task = await waitTask(call, exec, result.task_id, budget)
      if (task) return { submitted: result, task, waited: task.status !== 'not_found' }
      return { submitted: result, waited: false, timeout: true }
    },
  },

  // NOTE: the six debug_* pipe commands (SteppableExecutor session protocol) are
  // deliberately NOT exposed as tools — MCP and CLI don't wrap them either; the
  // script-debugging UX belongs to the Editor's Script Debugger window.
]

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null
}

// ---------------------------------------------------------------------------
// Discovery (no Unity connection — local pipe enumeration, mirrors the CLI scan)
// ---------------------------------------------------------------------------

const PIPE_PREFIX = 'unity_use_'

/** List live UnityUse pipe servers (one per running Editor/Player host).
 * Mirrors UnityUseCore's NamedPipeEnumerator: Windows lists \\.\pipe\, Unix
 * scans GetTempPath() (os.tmpdir()) with a /tmp fallback — .NET lays sockets
 * at $TMPDIR/CoreFxPipe_<name>, /tmp only on Linux — plus the raw-name
 * variant, stripped to the logical name. */
function scanPipes(query: string | undefined): { pipes: Array<{ name: string; project_name: string }> } {
  const names = new Set<string>()
  const dirs = process.platform === 'win32'
    ? ['\\\\.\\pipe\\']
    : [...new Set([tmpdir().replace(/\/$/, ''), '/tmp'])]
  for (const dir of dirs) {
    let entries: string[]
    try {
      entries = readdirSync(dir)
    } catch {
      continue
    }
    for (const entry of entries) {
      if (entry.startsWith(PIPE_PREFIX)) {
        names.add(entry)
      } else if (process.platform !== 'win32' && entry.startsWith(`CoreFxPipe_${PIPE_PREFIX}`)) {
        names.add(entry.slice('CoreFxPipe_'.length))
      }
    }
  }
  const needle = query?.toLowerCase()
  const pipes = [...names]
    .filter((name) => needle === undefined || name.toLowerCase().includes(needle))
    .sort()
    .map((name) => ({ name, project_name: stripHashSuffix(name).slice(PIPE_PREFIX.length) }))
  return { pipes }
}

// ---------------------------------------------------------------------------
// Documentation tools (no Unity connection — local reads only)
// ---------------------------------------------------------------------------
// Single source: `Docs/Embedded/` in the NovaUnityUse repo (the same files the
// C# binaries embed via EmbeddedResource and serve through script_ref/usl_ref/
// workflow — see Docs/Embedded/README.md). The plugin ships a copy (package.json
// `files`), resolved module-relative; the session workspace is the dev fallback.

/** The plugin-shipped copy: lib/dsh/index.js → <plugin>/Docs/Embedded/. */
const SHIPPED_DOC_ROOT = fileURLToPath(new URL('../../Docs/Embedded/', import.meta.url))

interface DocToolSpec {
  name: string
  kind: 'script_ref' | 'usl_ref' | 'workflow'
  description: string
  sections?: string[]
}

const DOC_TOOLS: DocToolSpec[] = [
  {
    name: 'unity_use_script_ref',
    kind: 'script_ref',
    description: 'UCMD script language reference (markdown, served from Docs/Embedded/script_ref/). '
      + 'Optional section — call without it first for the overview. Sections: builtin, csharp_diff, '
      + 'safety, addon (the language reference is a C# delta-pack — parts identical to C# are not '
      + 'repeated). Same content the MCP script_ref tool embeds.',
    sections: ['builtin', 'csharp_diff', 'safety', 'addon'],
  },
  {
    name: 'unity_use_usl_ref',
    kind: 'usl_ref',
    description: 'USL sequence-language reference (markdown, served from Docs/Embedded/usl_ref/). USL is a '
      + 'deliberately tiny language — the no-argument overview IS the whole language at a glance. '
      + 'Sections: reference (lexical conventions + verb table + targeting/frame semantics/waits/'
      + 'backends/error semantics), examples. Call it before writing your first sequence script.',
    sections: ['reference', 'examples'],
  },
  {
    name: 'unity_use_workflow',
    kind: 'workflow',
    description: 'NovaUnityUse workflow guide (markdown, Docs/Embedded/workflow/overview.md): quick '
      + 'start, typical flows (scene exploration, script execution, temp scripts), path formats, '
      + 'common script examples, caveats. Read this when unsure how to begin.',
  },
]

function docRoots(exec: ToolExecution): string[] {
  const base = exec.agent?.session.header.cwd
  const roots = [SHIPPED_DOC_ROOT]
  if (base !== undefined && isAbsolute(base)) roots.push(join(base, 'Docs/Embedded'))
  return roots
}

function readDoc(kind: DocToolSpec['kind'], section: string | undefined, exec: ToolExecution): string {
  const file = `${section ?? 'overview'}.md`
  const roots = docRoots(exec)
  for (const root of roots) {
    try {
      return readFileSync(join(root, kind, file), 'utf-8')
    } catch {
      // try the next root
    }
  }
  // Distinguish "unknown section" (list what exists) from "docs not found".
  for (const root of roots) {
    let entries: string[]
    try {
      entries = readdirSync(join(root, kind))
    } catch {
      continue
    }
    const available = entries
      .filter((name) => name.endsWith('.md') && name !== 'overview.md')
      .map((name) => name.slice(0, -3))
      .sort()
    throw new UnityUseError(
      'cli',
      `unknown ${kind} section '${section}' — available: ${available.length > 0 ? available.join(', ') : '(none besides overview)'}`,
    )
  }
  throw new UnityUseError(
    'cli',
    `Docs/Embedded/${kind}/ not found (looked in ${roots.join('; ')}) — the plugin ships a copy at install time; `
    + 'point the session workspace at the NovaUnityUse repo or reinstall the bundle',
  )
}

export function apply(ctx: Context): void {
  for (const spec of SPECS) {
    const tool = forward(spec)
    ctx.tools.register(defineTool({
      name: tool.name,
      description: tool.description,
      parameters: tool.params,
      output: { schema: { type: 'json' }, render: (_args, value) => [{ type: 'text', text: JSON.stringify(value, null, 2) }] },
      async execute(args, exec) {
        const all = args as Record<string, unknown>
        const target = resolveTarget(typeof all.project === 'string' ? all.project : undefined, exec)
        const call = callerFor(target, exec)
        const run = tool.run ?? ((a: Record<string, unknown>, c: Caller) => c(tool.command, payload(a), tool.timeoutMs))
        return json(await run(args as Record<string, unknown>, call, exec))
      },
    }))
  }

  ctx.tools.register(defineTool({
    name: 'unity_use_scan',
    description: 'Scan for live NovaUnityUse pipe servers — one per running Unity Editor/Player host. '
      + 'Each entry names the pipe and its project; pass a project\'s name as the `project` argument '
      + 'to any other unity_use_* tool to target it. Use this when the workspace has no '
      + '.unityuse/connection or the task spans multiple editors (e.g. reference project A while '
      + 'configuring project B). Local pipe enumeration only — LAN Players are not discoverable here (use CLI/MCP scan with include_lan). No Unity connection needed.',
    parameters: {
      query: { type: 'string', description: 'Case-insensitive substring of the pipe/project name to filter by.' },
    },
    output: { schema: { type: 'json' }, render: (_args, value) => [{ type: 'text', text: JSON.stringify(value, null, 2) }] },
    async execute(args) {
      const query = (args as Record<string, unknown>).query
      return json(scanPipes(typeof query === 'string' && query !== '' ? query : undefined))
    },
  }))

  for (const spec of DOC_TOOLS) {
    ctx.tools.register(defineTool({
      name: spec.name,
      description: spec.description,
      parameters: {
        section: { type: 'string', description: 'Section to fetch; omit for the overview.' },
      },
      output: { schema: { type: 'string' }, render: (_args, value) => [{ type: 'text', text: String(value) }] },
      async execute(args, exec) {
        const section = (args as Record<string, unknown>).section
        return readDoc(spec.kind, typeof section === 'string' && section !== '' ? section : undefined, exec)
      },
    }))
  }
}
