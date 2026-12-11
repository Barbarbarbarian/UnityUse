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

/** A number token spelled as Unity writes it, where JSON.stringify would normalize
 * it away: `1.0` (a float that happens to be whole), `18446744073709551615`. */
class Token {
  readonly text: string

  constructor(text: string) {
    this.text = text
  }
}

const num = (text: string): Token => new Token(text)

/** The success envelope around a result that may contain {@link num} tokens. */
function tokenFrame(result: unknown, reminder = 'null'): string {
  // A token travels through stringify as a private string marker and is unwrapped afterwards
  const json = JSON.stringify(result, (_key, item: unknown) => (item instanceof Token ? `\u0000${item.text}\u0000` : item))
  return rawFrame(json!.replace(/"\\u0000([^"]*)\\u0000"/g, '$1'), reminder)
}

/** A tree node as Unity's hierarchy list and find_objects report it (GameObjectInfo.CreateBase):
 * the path first, the instance id and name last. `name` defaults to the last path segment. */
function node(fields: Record<string, unknown>): Record<string, unknown> {
  const { path, ...rest } = fields
  const name = rest.name ?? String(path).split('/').pop()
  return { path, scene: 'GardenScene', active: true, active_self: true, childCount: 0, tag: 'Untagged', layer: '0 (Default)', components: ['Transform'], ...rest, name }
}

const prefabNode = {
  is_prefab_instance: true,
  prefab_instance_status: 'Connected',
  nearest_prefab_instance_root: 'Level/Props/Crate',
  outermost_prefab_instance_root: 'Level/Props/Crate',
  prefab_asset_path: 'Assets/Prefabs/Crate.prefab',
}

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

  // ── list_hierarchy ──
  /** A node without a name is not a tree node: the reader insists on the key, and the
   * exception escapes the command's catch — a connection error with the exception's text. */
  hierarchyNameless: okFrame({ path: '/', children: [{ path: 'Broken', active: true, childCount: 0, instance_id: 5 }, { path: 'Fine', active: true, childCount: 0, instance_id: 6, name: 'Fine' }] }),
  /** --scripts-only answers with component_details (type + enabled) instead of component names. */
  hierarchyScriptsOnly: okFrame({
    path: 'Root',
    children: [
      node({
        path: 'Root/Player',
        tag: 'Player',
        childCount: 1,
        components: ['Transform', 'Rigidbody', 'PlayerController'],
        component_details: [{ type: 'Rigidbody', enabled: true }, { type: 'PlayerController', enabled: false }],
        children: [node({ path: 'Root/Player/CameraRoot', components: ['Transform', 'CinemachineVirtualCamera'], component_details: [{ type: 'CinemachineVirtualCamera', enabled: true }] })],
      }),
      node({ path: 'Root/UI', active: false, active_self: false, components: ['Transform', 'Canvas'], component_details: [{ type: 'Canvas', enabled: true }, { type: 'GraphicRaycaster', enabled: true }] }),
      node({ path: 'Root/Manager', components: ['Transform', 'GameManager'], component_details: [{ type: '', enabled: true }, { type: 'GameManager', enabled: true }] }),
      // no scripts at all: nothing to list
      node({ path: 'Root/Empty' }),
    ],
  }),
  /** --include-prefab-info: the prefab tag behind a node, the asset path behind that. */
  hierarchyPrefab: okFrame({
    path: '/',
    children: [
      node({
        path: 'Level',
        childCount: 3,
        instance_id: -100,
        name: 'Level',
        children: [
          node({ path: 'Level/Props', childCount: 2, instance_id: -101, name: 'Props', children: [
            node({ ...prefabNode, path: 'Level/Props/Crate', prefab_asset_type: 'Regular', instance_id: -102, name: 'Crate' }),
            node({ ...prefabNode, path: 'Level/Props/Crate/Inner', nearest_prefab_instance_root: 'Level/Props/Crate/Inner', outermost_prefab_instance_root: 'Level/Props/Crate', prefab_asset_type: 'Variant', prefab_instance_status: 'Disconnected', prefab_asset_path: 'Assets/Prefabs/Crate_Inner_Variant.prefab', instance_id: -103, name: 'Inner' }),
          ] }),
          node({ ...prefabNode, path: 'Level/Statue', nearest_prefab_instance_root: 'Level/Statue', outermost_prefab_instance_root: 'Level/Statue', prefab_asset_type: 'Model', prefab_asset_path: 'Assets/Models/Statue.fbx', childCount: 4, children_truncated: true, components: ['Transform', 'LODGroup'], instance_id: -104, name: 'Statue' }),
          node({ ...prefabNode, path: 'Level/Ruin', nearest_prefab_instance_root: 'Level/Ruin', outermost_prefab_instance_root: 'Level/Ruin', prefab_asset_type: 'MissingAsset', prefab_asset_path: '', childCount: 2, active: false, instance_id: -105, name: 'Ruin' }),
        ],
      }),
    ],
  }),
  /** An asset query: one root — the Prefab that was asked for — with the levels below it. */
  hierarchyAsset: okFrame({
    path: 'Player.prefab',
    children: [
      node({
        path: 'Player',
        childCount: 2,
        instance_id: 0,
        components: ['Transform', 'Rigidbody', 'CapsuleCollider'],
        children: [
          node({ path: 'Player/Model', childCount: 3, components: ['Transform', 'SkinnedMeshRenderer'] }),
          node({ path: 'Player/CameraRoot', childCount: 0 }),
        ],
      }),
    ],
  }),

  // ── get_object ──
  /** A scene object with everything get_object fills: component details with their
   * structured entries, the children note, screen geometry. */
  objectCamera: tokenFrame({
    path: 'Cameras/FPS_Controller/MainCamera',
    scene: 'GardenScene',
    active: true,
    active_self: true,
    childCount: 2,
    children_truncated: true,
    tag: 'MainCamera',
    layer: '11 (Camera)',
    components: ['Transform', 'Camera', 'AudioListener', 'Missing Script'],
    componentDetails: [
      {
        type: 'Transform',
        enabled: null,
        properties: 'position: (0.00, 1.50, -6.00)\nlocalPosition: (0.00, 1.50, -6.00)\nlocalRotation: (0.00, 0.00, 0.00, 1.00)\n  ── euler: (0.00, 0.00, 0.00)\n_truncated: 5 more',
        property_entries: [
          { key: 'm_LocalPosition', value: [num('0.0'), num('1.5'), num('-6.0')], display: '(0.00, 1.50, -6.00)' },
          { key: 'm_LocalRotation', value: { x: num('0.0'), y: num('0.0'), z: num('0.0'), w: num('1.0') }, display: '(0.00, 0.00, 0.00, 1.00)', note: 'euler: (0.00, 0.00, 0.00)' },
          { key: 'm_LocalEulerAnglesHint', value: { x: num('0.0'), y: num('0.0'), z: num('0.0') }, display: '(0.00, 0.00, 0.00)' },
          { key: 'm_GameObject', value: -429800, display: 'MainCamera (InstanceId: -429800)' },
          { key: 'm_Father', value: -429810, display: 'FPS_Controller (InstanceId: -429810)' },
          { key: '_truncated', value: 5, display: '5 more' },
        ],
      },
      {
        type: 'Camera',
        enabled: true,
        properties: 'enabled: True\nfield of view: 60.00\nnear clip plane: 0.30\nfar clip plane: 1000.00\nculling Mask: Everything\ntarget Texture: None',
        property_entries: [
          { key: 'enabled', value: true, display: 'True' },
          { key: 'field of view', value: num('60.0'), display: '60.00' },
          { key: 'near clip plane', value: num('0.3'), display: '0.30' },
          { key: 'far clip plane', value: num('1000.0'), display: '1000.00' },
          { key: 'culling Mask', value: 18446744073709551615, display: 'Everything' },
          { key: 'target Texture', value: null, display: 'None' },
        ],
      },
      { type: 'AudioListener', enabled: false, properties: 'enabled: False', property_entries: [{ key: 'enabled', value: false, display: 'False' }] },
      { type: 'Missing Script', enabled: null, properties: '' },
    ],
    screen_pos: [num('512.5'), num('384.25')],
    screen_size: [num('1920.0'), num('1080.0')],
    screen_camera: 'MainCamera',
    instance_id: -429800,
    name: 'MainCamera',
  }),
  /** --children: one page of navigation stubs instead of the "not expanded here" note. */
  objectChildren: tokenFrame({
    path: 'Canvas/Menu/StartButton',
    scene: 'GardenScene',
    active: true,
    active_self: true,
    childCount: 3,
    tag: 'Untagged',
    layer: '5 (UI)',
    components: ['Transform', 'Image', 'Button'],
    componentDetails: [
      {
        type: 'RectTransform',
        enabled: null,
        properties: 'anchoredPosition: (0.00, -120.00)\nsizeDelta: (240.00, 64.00)\npivot: (0.50, 0.50)',
        property_entries: [
          { key: 'm_AnchoredPosition', value: { x: num('0.0'), y: num('-120.0') }, display: '(0.00, -120.00)' },
          { key: 'm_SizeDelta', value: { x: num('240.0'), y: num('64.0') }, display: '(240.00, 64.00)' },
        ],
        note: 'layout_source: driven by VerticalLayoutGroup on Canvas/Menu',
      },
      { type: 'Image', enabled: true, properties: 'color: (1.00, 1.00, 1.00, 1.00)', property_entries: [{ key: 'm_Color', value: { r: num('1.0'), g: num('1.0'), b: num('1.0'), a: num('1.0') }, display: '(1.00, 1.00, 1.00, 1.00)' }] },
      { type: 'Button', enabled: true, properties: 'interactable: True\ntransition: ColorTint', property_entries: [{ key: 'm_Interactable', value: true, display: 'True' }] },
    ],
    children_summary: {
      total: 3,
      truncated: false,
      items: [
        { id: -500101, name: 'Label', active: true, childCount: 0, components: ['RectTransform', 'TextMeshProUGUI'] },
        { id: -500102, name: 'Icon', active: false, childCount: 2, components: ['RectTransform', 'Image'] },
        { id: -500103, name: 'Glow', active: false, childCount: 0, components: [] },
      ],
    },
    screen_rect: [num('816.0'), num('428.0'), num('240.0'), num('64.0')],
    screen_size: [1920, 1080],
    screen_geometry_note: 'edit mode: layout not driven yet — the rect is the serialized RectTransform; run in Play mode for the driven layout',
    instance_id: -500100,
    name: 'StartButton',
  }),
  /** --props: only the requested fields per component, and the ones nobody has. */
  objectPropsFilter: tokenFrame({
    path: 'Root/Player',
    scene: 'GardenScene',
    active: true,
    active_self: true,
    childCount: 1,
    children_truncated: true,
    tag: 'Player',
    layer: '0 (Default)',
    components: ['Transform', 'Rigidbody', 'PlayerController'],
    componentDetails: [
      {
        type: 'Transform',
        enabled: null,
        properties: 'm_LocalPosition = (0.00, 0.00, 0.00)',
        property_entries: [
          { key: 'm_LocalPosition', value: { x: num('0.0'), y: num('0.0'), z: num('0.0') }, display: '(0.00, 0.00, 0.00)', note: 'euler: (0.00, 0.00, 0.00)' },
          { key: '_truncated', value: 11, display: '11 more' },
        ],
      },
      { type: 'Rigidbody', enabled: true, properties: '(no requested fields on this component)', property_entries: [] },
      { type: 'PlayerController', enabled: true, properties: 'move Speed = 6.50\nmax Speed = 12', property_entries: [{ key: 'move Speed', value: num('6.5'), display: '6.50' }, { key: 'max Speed', value: 12, display: '12' }] },
    ],
    missing: ['currentAngl', 'text'],
    instance_id: -429700,
    name: 'Player',
  }),
  /** --include-prefab-overrides: the instance's summary and its override lists. */
  objectPrefab: tokenFrame({
    path: 'Level/Walls',
    scene: 'GardenScene',
    active: true,
    active_self: true,
    childCount: 4,
    children_truncated: true,
    tag: 'Untagged',
    layer: '0 (Default)',
    components: ['Transform'],
    is_prefab_instance: true,
    prefab_asset_path: 'Assets/Prefabs/Walls.prefab',
    prefab_asset_type: 'Regular',
    prefab_instance_status: 'Connected',
    nearest_prefab_instance_root: 'Level/Walls',
    outermost_prefab_instance_root: 'Level/Walls',
    has_overrides: true,
    added_component_count: 1,
    removed_component_count: 1,
    added_gameobject_count: 2,
    object_override_count: 3,
    override_scope_root: 'Level/Walls',
    prefab_overrides: [{ path: 'm_LocalPosition.y', type: 'Property' }, { path: 'm_LocalScale.x', type: 'Property' }, { path: 'm_Name', type: 'Property' }],
    prefab_added_components: [{ path: 'Level/Walls/Door', type: 'BoxCollider' }],
    prefab_removed_components: [{ path: 'Level/Walls/Window', type: 'MeshRenderer' }],
    prefab_added_gameobjects: [{ path: 'Level/Walls/Torch', name: 'Torch' }, { path: 'Level/Walls/Torch/Light', name: 'Light' }],
    componentDetails: [{ type: 'Transform', enabled: null, properties: 'localPosition: (0.00, 0.00, 0.00)', property_entries: [{ key: 'm_LocalPosition', value: { x: num('0.0'), y: num('0.0'), z: num('0.0') }, display: '(0.00, 0.00, 0.00)' }] }],
    instance_id: -429600,
    name: 'Walls',
  }),
  /** The same prefab, asked at a nested instance: the overrides belong to the outer root. */
  objectPrefabNested: okFrame({
    path: 'Level/Walls/Inner',
    scene: 'GardenScene',
    active: true,
    active_self: true,
    childCount: 0,
    tag: 'Untagged',
    layer: '0 (Default)',
    components: ['Transform'],
    is_prefab_instance: true,
    prefab_asset_path: 'Assets/Prefabs/Walls_Inner.prefab',
    prefab_asset_type: 'Variant',
    prefab_instance_status: 'Connected',
    nearest_prefab_instance_root: 'Level/Walls/Inner',
    outermost_prefab_instance_root: 'Level/Walls',
    has_overrides: false,
    added_component_count: 0,
    removed_component_count: 0,
    added_gameobject_count: 0,
    object_override_count: 0,
    override_scope_root: 'Level/Walls',
    instance_id: -429650,
    name: 'Inner',
  }),
  /** A ScriptableObject asset: no GameObject fields at all. */
  objectScriptable: tokenFrame({
    so_type: 'ItemDatabase',
    serialized_fields: [
      { name: 'items', type: 'List<ItemDefinition>', value: '[3 items]' },
      { name: 'default Item', type: 'ItemDefinition', value: 'Sword (InstanceId: 91055)' },
      { name: 'gold Multiplier', type: 'System.Single', value: num('1.5') },
    ],
    instance_id: 91001,
    name: 'ItemDatabase',
    asset_path: 'Assets/Data/ItemDatabase.asset',
    asset_guid: '3f2a9c1e5b7d4e6f8a0b1c2d3e4f5a6b',
    asset_type: 'scriptable_object',
  }),
  /** The object inside a wrapper rather than as the result itself. */
  objectNested: okFrame({ success: true, object: { name: 'Wrapped', instance_id: 77, path: 'Wrapped', active: true, active_self: false, childCount: 1, components: ['Transform', 'Light'], componentDetails: [{ type: 'Light', enabled: true, properties: 'intensity: 1.00' }] }, missing: ['nope'] }),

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
