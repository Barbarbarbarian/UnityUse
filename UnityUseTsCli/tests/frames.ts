/** The frames the scripted Unity answers with.
 *
 * `fixture(name)` is a frame captured from a real Editor (tests/fixtures/, the
 * capturing machine's paths replaced), kept byte for byte as Unity sent it — the
 * `--json` output echoes it, so the exact text is part of the contract.
 *
 * FRAMES are built here for the shapes no capture covers: the Editor was not put
 * through a domain reload or a failing compile just to get a frame. The field
 * names and their order are the Unity-side result classes' (Editor/Commands and
 * Runtime/Commands), so these exercise the same readers a real response does. */

import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { okFrame } from './fake-unity.ts'

const FIXTURE_DIR = join(import.meta.dirname, 'fixtures')

/** A captured frame. A legacy `{"Error": …}` frame carries no id; every other has
 * `<ID>` where the scripted server substitutes the request's id. */
export function fixture(name: string): string {
  return readFileSync(join(FIXTURE_DIR, `${name}.json`), 'utf-8').trim()
}

const completedTask = {
  task_id: 'task_refresh_7f3a',
  kind: 'refresh_assets',
  status: 'completed',
  phase: 'done',
  attempt: 1,
  scheduled_at: '2026-01-02T03:04:05.0000000+00:00',
  started_at: '2026-01-02T03:04:05.1000000+00:00',
  completed_at: '2026-01-02T03:04:09.5000000+00:00',
  survives_reload: true,
  survives_editor_restart: false,
  result: { success: true, script_compile: { state: 'up_to_date', compiled_assemblies: ['Assembly-CSharp', 'UnityMcp.Runtime'] } },
  error: null,
}

const workingTask = {
  task_id: 'task_tests_a91c',
  kind: 'run_tests',
  status: 'working',
  phase: 'started',
  attempt: 1,
  scheduled_at: '2026-01-02T03:05:00.0000000+00:00',
  started_at: '2026-01-02T03:05:00.2000000+00:00',
  completed_at: null,
  survives_reload: true,
  survives_editor_restart: false,
  result: null,
  error: null,
}

const failedTask = {
  task_id: 'task_usl_e4d2',
  kind: 'run_usl',
  status: 'failed',
  phase: 'done',
  attempt: 2,
  scheduled_at: '2026-01-02T03:06:00.0000000+00:00',
  started_at: '2026-01-02T03:06:00.3000000+00:00',
  completed_at: '2026-01-02T03:06:04.0000000+00:00',
  survives_reload: false,
  survives_editor_restart: false,
  result: null,
  error: { message: 'Line 12: no object at path Player/Missing', kind: 'usl_target_missing' },
}

const compileVerdict = (state: string, note: string | null, extra: Record<string, unknown> = {}): Record<string, unknown> => ({
  state,
  ...(note === null ? {} : { note }),
  stale_assemblies: [],
  never_assemblies: [],
  failed_assemblies: [],
  first_error: '',
  raced_assemblies: [],
  raced_files: [],
  blocked_assemblies: [],
  blocked_by: {},
  compiled_assemblies: [],
  ...extra,
})

/** The success envelope around a result given as JSON text (for what JSON.stringify cannot spell). */
const rawFrame = (result: string, reminder = 'null'): string =>
  `{"id":"<ID>","success":true,"result":${result},"timestamp":"2026-01-02T03:04:05.6789012+00:00","protocol_version":1,"_reminder":${reminder}}`

export const FRAMES = {
  // ── status ──
  statusTask: okFrame({ success: true, found: true, task: completedTask }),
  statusTaskFailed: okFrame({ success: true, found: true, task: failedTask }),
  statusTasks: okFrame({ success: true, tasks: [workingTask, failedTask], count: 2 }),
  statusTasksEmpty: okFrame({ success: true, tasks: [], count: 0 }),
  /** The Player variant: identity under "player", device and liveness sections, no compile. */
  statusPlayer: okFrame({
    success: true,
    player: {
      status: 'ok',
      product_name: 'Garden Game',
      unity_version: '2022.3.62f3c1',
      render_pipeline: 'URP',
      current_scene: 'GardenScene',
      is_playing: true,
      is_editor: false,
      run_in_background: false,
      editor_interaction_mode: null,
      package_is_link: null,
      package_path: null,
      package_version: null,
      log_file_path: 'D:/Builds/Garden/Player.log',
      project_path: 'D:/Builds/Garden/Garden.exe',
    },
    platform: 'WindowsPlayer',
    device_model: 'System Product Name (System manufacturer)',
    device_name: 'DESKTOP-GARDEN',
    operating_system: 'Windows 11  (10.0.0) 64bit',
    uptime_seconds: 123.5,
    is_focused: true,
    persistent_data_path: 'C:/AppData/LocalLow/Acme/Garden Game',
    screen_resolution: '2560x1440',
    usl: {
      success: true,
      status: 'running',
      task_id: 'task_usl_1',
      finished_reason: '',
      script_path: 'Assets/USL/demo.usl',
      current_line: 12,
      total_lines: 48,
      elapsed_ms: 3400,
      events_dispatched: 27,
      backend: 'dispatch',
      submitted_in_play: true,
      failures: [],
      error: null,
    },
  }),
  /** The same, degraded: the USL section could not answer. */
  statusPlayerDegraded: okFrame({
    success: true,
    player: { product_name: 'Garden Game', unity_version: '2022.3.62f3c1', current_scene: 'GardenScene', run_in_background: false, is_playing: true },
    platform: 'Android',
    device_model: 'Pixel 8',
    device_name: 'pixel_8',
    operating_system: 'Android OS 14 / API-34',
    uptime_seconds: 1.0,
    is_focused: false,
    persistent_data_path: '/storage/emulated/0/Android/data/com.acme.garden/files',
    screen_resolution: '1080x2400',
    usl_unavailable: 'usl_status failed: USL is not available in the Player',
  }),
  statusCompileFailed: okFrame({
    success: true,
    editor: {
      status: 'ok',
      unity_version: '6000.0.30f1',
      render_pipeline: 'HDRP',
      current_scene: '',
      is_playing: true,
      is_editor: true,
      run_in_background: false,
      editor_interaction_mode: 'default',
      package_is_link: false,
      package_path: 'Packages/com.cybermaestro.unityuse',
      package_version: '1.0.0',
      log_file_path: 'D:/Dev/UnitySandbox/Editor.log',
      project_path: 'D:\\Dev\\UnitySandbox',
    },
    is_paused: true,
    is_updating: true,
    compile: compileVerdict('failed', '3 assemblies failed in the last compile round', {
      stale_assemblies: ['Assembly-CSharp'],
      never_assemblies: ['New.Plugin'],
      failed_assemblies: ['Foo.Editor', 'Bar.Tests'],
      first_error: 'Assets/Editor/Broken.cs(12,9): error CS1002: ; expected',
      blocked_assemblies: ['Baz.Editor'],
      blocked_by: { 'Baz.Editor': 'Foo.Editor' },
    }),
    compile_requested: true,
    compile_settling: true,
    usl_unavailable: 'usl_status failed: Object disposed',
  }),
  /** A section that cannot answer says so instead of failing the command. */
  statusUnavailable: okFrame({
    success: true,
    editor: { unity_version: '2022.3.62f3c1', project_path: 'D:\\Dev\\UnitySandbox' },
    is_paused: false,
    is_updating: false,
    compile_unavailable: 'compile verdict failed: Library/ScriptAssemblies is not readable',
    compile_requested: false,
    compile_settling: false,
    usl: { status: 'idle', task_id: '', finished_reason: '', script_path: '', current_line: 0, total_lines: 0, error: { message: '' } },
  }),
  /** Text outside ASCII, escapes, and number tokens that must survive a rewrite as written
   * (`1.50`, `1E+05`, `-0`, 20 digits — JSON.stringify would normalize them away, so the
   * text is spelled out). */
  statusTricky: rawFrame(
    [
      '{"success":true,"editor":{"unity_version":"2022.3.62f3c1",',
      '"current_scene":"场景 \\"一\\" \\\\ \\n\\t😀",',
      '"render_pipeline":"URP & \' + ` <b>",',
      '"project_path":"D:\\\\Dev\\\\场景","package_is_link":true,"package_path":"Packages\\\\UnityUsePackage","package_version":"1.0.1"},',
      '"is_paused":false,"compile":{"state":"stale","stale_assemblies":["Assembly-CSharp","游戏.Editor"],"failed_assemblies":[],"first_error":""},',
      '"uptime_seconds":1.0E+17,"big":12345678901234567890,"pi":1.50,"exp":1E+05,"neg":-0,"tiny":1.5e-7}',
    ].join(''),
    '"提示：可复用的脚本是 <b>addons</b> & more \'quoted\' `code` 😀"',
  ),

  // ── list_addons ──
  addonsEmpty: okFrame({ count: 0, addons: [] }),
  addonsEdge: okFrame({
    count: 3,
    addons: [
      { name: null, path: 'Assets/a.ucmd' },
      { path: null, description: '', category: '', parameters: [{ name: 'x' }, { name: 'y', type: 'int', default_value: null }] },
      { name: 'Zed', description: '中文 描述 😀 <b>&\'', category: 'Cat', parameters: [], path: 'Assets\\Addons\\zed.ucmd' },
    ],
  }),

  // ── refresh_assets ──
  refreshStub: okFrame({
    success: true,
    task_id: 'task_refresh_9c21',
    status: 'working',
    completion_marker: 'refresh_assets finished id=task_refresh_9c21',
    message: 'Refresh scheduled (task task_refresh_9c21)',
    error: null,
    play_mode_before: 'edit',
    play_mode_action: 'none',
    play_mode_after: 'edit',
    will_resume: false,
    blocking_task_id: '',
    script_compile: compileVerdict('stale', '2 imported script sources are newer than their dlls — a compile is due', {
      stale_assemblies: ['Assembly-CSharp'],
    }),
  }),
  refreshStubNoNote: okFrame({
    success: true,
    task_id: 'task_refresh_1a2b',
    status: 'working',
    message: 'Refresh scheduled while in Play mode: exit requested first (task task_refresh_1a2b)',
    error: null,
    play_mode_before: 'play',
    play_mode_action: 'exit',
    play_mode_after: 'pending',
    will_resume: false,
    blocking_task_id: '',
    script_compile: compileVerdict('up_to_date', null),
  }),

  // ── play_mode ──
  playModeStub: okFrame({
    success: true,
    task_id: 'task_playmode_51bd',
    status: 'working',
    completion_marker: 'play_mode finished id=task_playmode_51bd',
    mode: 'play',
    message: 'Play mode switch scheduled (entering)',
  }),
  playModeNoResult: `{"id":"<ID>","success":true,"timestamp":"2026-01-02T03:04:05.6789012+00:00","protocol_version":1,"_reminder":null}`,
  playModeResultNotObject: okFrame('queued'),

  // ── find_references ──
  references: okFrame({
    target: { name: 'Main Camera', path: 'Cameras/FPS_Controller/MainCamera', instance_id: -429800 },
    references: [
      {
        source: { name: 'PlayerFollowCamera', path: 'Cameras/FPS_Controller/PlayerFollowCamera', instance_id: -429828 },
        component: 'CinemachineVirtualCamera',
        property: 'Follow',
        matched_type: 'Transform',
      },
      {
        source: { name: 'PlayerFollowCamera', path: 'Cameras/FPS_Controller/PlayerFollowCamera', instance_id: -429828 },
        component: 'CinemachineVirtualCamera',
        property: 'LookAt',
        matched_type: 'Transform',
      },
    ],
    count: 2,
    truncated: false,
  }),
  referencesTruncated: okFrame({
    target: { name: 'Canvas', path: 'Canvas', instance_id: 1001 },
    references: [
      { source: { name: 'EventSystem', path: 'EventSystem', instance_id: 1002 }, component: 'StandaloneInputModule', property: '', matched_type: 'GameObject' },
      { component: 'GraphicRaycaster', property: 'eventCamera' },
    ],
    count: 50,
    truncated: true,
  }),

  // ── the failure shapes the --json pipeline lifts into the standard envelope ──
  /** A Runtime Player's `{error: ...}` return: no success field to tell it by. */
  resultError: okFrame({ error: 'Object not found at path: Cameras/Nope' }),
  resultNotObject: okFrame('ok'),
  /** Unity answered, but not with a result the readers expect. */
  noResult: `{"id":"<ID>","success":true,"timestamp":"2026-01-02T03:04:05.6789012+00:00","protocol_version":1,"_reminder":null}`,
  noAddons: okFrame({ count: 2 }),
}

/** A top-level failure with a typed error (run_tests' dirty-scene refusal, Unity's own pre-check). */
export const dirtySceneFrame = (command: string): string =>
  `{"id":"<ID>","success":false,"error":{"type":"dirty_scene","message":"Scene 'GardenScene' has unsaved changes. Save or discard them before ${command}."},`
  + `"timestamp":"2026-01-02T03:04:05.6789012+00:00","protocol_version":1,"_reminder":null}`

/** The legacy failure frame: a handler exception, an unknown command, an oversized response. */
export const legacyErrorFrame = (message: string): string =>
  JSON.stringify({ Error: message, protocol_version: 1 })
