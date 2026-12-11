/** The parity matrix. Every case is run through the C# engine once
 * (tests/record-golden.ts writes tests/golden/<id>.json) and through this engine
 * on every test run (tests/golden.test.ts): stdout, stderr, the exit code, what
 * the Unity side received and what was saved must all match after normalizeGolden().
 *
 * Add cases whenever you port or fix a command — the recorder captures what
 * UnityUse.exe actually does, quirks included; this engine's job is to match it.
 *
 * A case is machine-independent by construction, so a recording taken on a
 * developer box (which may have real Editors running) replays on a clean CI
 * runner: scripted instances are addressed explicitly or found through a `scan`
 * query that only matches them, and the few "how many others are live" counts
 * are normalized. Flows that LIST every live instance (ambiguity errors,
 * auto-pair announcements) cannot be recorded that way — they are covered by
 * unit tests with a scripted instance list instead.
 */

import { okFrame } from './fake-unity.ts'
import type { FakeBehavior, FakeInstance } from './fake-unity.ts'
import { FRAMES, dirtySceneFrame, fixture, legacyErrorFrame } from './frames.ts'

export interface GoldenCase {
  /** Id, also the file stem under tests/golden/. */
  readonly id: string
  /** Arguments after the program name. `<PIPE>`, `<PORT>` and `<PROJECT>` stand
   * for the first scripted instance's pipe name / TCP port / project path;
   * `<PIPE:name>` etc. for a named one. */
  readonly argv: readonly string[]
  /** Extra environment for the run. UNITYUSE_JSON / UNITYUSE_LOG_FILE / UNITYUSE_DEBUG
   * are scrubbed first, so a case only sees them when it sets them here. */
  readonly env?: Readonly<Record<string, string>>
  /** Files created in the run directory before the command starts (same placeholders). */
  readonly files?: Readonly<Record<string, string>>
  /** Scripted Unity instances (tests/fake-unity.ts) started before the command. */
  readonly unity?: readonly FakeInstance[]
  /** Reserve a TCP port, release it, and expose it as `<CLOSED_PORT>` — nothing listens there. */
  readonly closedPort?: boolean
  /** The command's output lists every live instance (the "pick one" errors). The
   * comparison then keeps the scripted instances only: a developer box may have
   * real Editors running, and the OS decides the listing order. */
  readonly listsInstances?: boolean
}

/** One `help <command>` per command of the frozen surface: verifies the long help text
 * this engine ships (src/command-details.json, extracted from the C# engine). */
const HELP_PER_COMMAND: GoldenCase[] = [
  'help', 'run', 'cwd', 'print', 'version',
  'scan', 'pair', 'list_hierarchy', 'get_object', 'find_objects', 'find_references',
  'execute_script', 'execute_code', 'execute_stdin', 'get_logs', 'await_log',
  'capture_screenshot', 'refresh_assets', 'status', 'list_addons', 'scan_tests',
  'run_tests', 'play_mode', 'click_ui', 'fill_input_field', 'run_usl',
  'profile_analyze', 'workflow', 'script_ref', 'usl_ref',
].map((name) => ({ id: `help-${name}`, argv: ['help', name] }))

const FAKE: FakeInstance = { name: 'fakegame' }
const OTHER: FakeInstance = { name: 'othergame' }
/** An Editor whose project is the directory the command runs in. */
const CWD_GAME: FakeInstance = { name: 'cwdgame', projectIsRunDir: true }
/** An Editor whose main loop is blocked: the pipe is there, nothing answers. */
const SILENT: FakeInstance = { name: 'silentgame', silent: true }
/** A Runtime Player build (found over TCP, reports is_editor=false). */
const PLAYER: FakeInstance = { name: 'playerbuild', tcp: true, ping: { is_editor: false, editor_interaction_mode: null, package_is_link: null, package_path: null } }
const LOCKED_PLAYER: FakeInstance = { ...PLAYER, token: 'secret' }

/** `.unityuse/connection` pointing at the first scripted instance, in the form `pair`
 * writes it. No project path: the placeholder would put raw backslashes into the
 * document on Windows, and the pipe name alone is what the connection goes by. */
const SAVED = '{"name":"<PIPE>","host":null,"port":null,"is_tcp":false,"token":null,"project_path":null}'

/** The scripted instance, answering the given commands with the given frames. */
const answering = (respond: Readonly<Record<string, string | FakeBehavior>>): FakeInstance => ({ ...FAKE, respond })

/** A command run in a directory that is already paired with the scripted instance. */
function paired(id: string, argv: readonly string[], instance: FakeInstance): GoldenCase {
  return { id, argv, unity: [instance], files: { '.unityuse/connection': SAVED } }
}

/** The scripted instance, answering one command with one frame. */
const status = (frame: string): FakeInstance => answering({ status: frame })
const addons = (frame: string): FakeInstance => answering({ list_addons: frame })
const refresh = (frame: string): FakeInstance => answering({ refresh_assets: frame })
const play = (frame: string): FakeInstance => answering({ play_mode: frame })
const find = (frame: string): FakeInstance => answering({ find_objects: frame })
const xref = (frame: string): FakeInstance => answering({ find_references: frame })
const hierarchy = (frame: string): FakeInstance => answering({ list_hierarchy: frame })
const object = (frame: string): FakeInstance => answering({ get_object: frame })

export const GOLDEN_CASES: readonly GoldenCase[] = [
  // ── entry forms ──
  { id: 'no-args', argv: [] },
  { id: 'help', argv: ['help'] },
  { id: 'help-upper', argv: ['HELP'] },
  { id: 'help-json', argv: ['help', '--json'] },
  { id: 'help-format-eq', argv: ['--format=json', 'help'] },
  { id: 'help-format-colon', argv: ['--format:json', 'help'] },
  { id: 'help-env-json', argv: ['help'], env: { UNITYUSE_JSON: '1' } },
  { id: 'help-top-long', argv: ['--help'] },
  { id: 'help-top-short', argv: ['-h'] },
  { id: 'help-alias', argv: ['help', 'lh'] },
  { id: 'help-case-insensitive', argv: ['help', 'HELP'] },
  { id: 'help-unknown', argv: ['help', 'nope'] },
  { id: 'help-unknown-json', argv: ['--json', 'help', 'nope'] },
  { id: 'help-too-many', argv: ['help', 'a', 'b'] },
  { id: 'help-unknown-alias', argv: ['help', 'zz'] },
  { id: 'sub-help-long', argv: ['get_object', '--help'] },
  { id: 'sub-help-short', argv: ['lh', '-h'] },
  { id: 'sub-help-alias-upper', argv: ['GO', '--help'] },
  { id: 'sub-help-not-last', argv: ['version', '--help', 'x'] },

  // ── version ──
  { id: 'version', argv: ['version'] },
  { id: 'version-json', argv: ['--json', 'version'] },
  { id: 'version-top-long', argv: ['--version'] },
  { id: 'version-top-short', argv: ['-v'] },
  { id: 'version-extra-arg', argv: ['version', 'x'] },

  // ── print / cwd ──
  { id: 'print', argv: ['print', 'hello', 'world'] },
  { id: 'print-empty', argv: ['print', ''] },
  { id: 'print-none', argv: ['print'] },
  { id: 'print-json', argv: ['--json', 'print', 'hi'] },
  { id: 'print-json-flag', argv: ['print', '--json'] },
  { id: 'print-json-true', argv: ['print', '--json=true'] },
  { id: 'cwd', argv: ['cwd'] },
  { id: 'cwd-json', argv: ['--json', 'cwd'] },
  { id: 'cwd-extra-arg', argv: ['cwd', 'x'] },

  // ── dispatch errors ──
  { id: 'unknown', argv: ['nope'] },
  { id: 'unknown-json', argv: ['--json', 'nope'] },
  { id: 'unknown-empty', argv: [''] },
  { id: 'unknown-case', argv: ['NOPE'] },

  // ── batch files ──
  { id: 'run-missing', argv: ['run', 'missing.txt'] },
  { id: 'run-directory', argv: ['run', '.'] },
  { id: 'run-no-arg', argv: ['run'] },
  {
    id: 'run-batch',
    argv: ['run', 'batch.txt'],
    files: {
      'batch.txt': [
        '// comments and blank lines are skipped but still counted',
        '',
        'print "double quoted   arg" \'single quoted\' a"b c"d',
        'cwd',
        'help version',
        'nope',
        'print after a failed command',
        '',
      ].join('\n'),
    },
  },

  // ── scan ──
  { id: 'scan-query', argv: ['scan', 'fakegame'], unity: [FAKE] },
  { id: 'scan-query-json', argv: ['--json', 'scan', 'fakegame'], unity: [FAKE] },
  { id: 'scan-verbose', argv: ['scan', 'fakegame', '--verbose'], unity: [FAKE] },
  { id: 'scan-verbose-json', argv: ['--json', 'scan', 'fakegame', '--verbose'], unity: [FAKE] },
  { id: 'scan-case-insensitive', argv: ['SCAN', 'FakeGame'], unity: [FAKE] },
  { id: 'scan-switch-false', argv: ['scan', 'fakegame', '--verbose=0'], unity: [FAKE] },
  { id: 'scan-silent', argv: ['scan', 'silentgame'], unity: [SILENT] },
  { id: 'scan-silent-json', argv: ['--json', 'scan', 'silentgame'], unity: [SILENT] },
  { id: 'scan-player', argv: ['scan', 'playerbuild'], unity: [PLAYER] },
  { id: 'scan-none', argv: ['scan', 'zzz-no-such-instance'] },
  { id: 'scan-none-json', argv: ['--json', 'scan', 'zzz-no-such-instance'] },
  { id: 'scan-unknown-option', argv: ['scan', '--verbos'] },
  { id: 'scan-bad-switch', argv: ['scan', '--verbose=maybe'] },

  // ── pair: a local Editor, addressed every way it can be ──
  // "N other instance(s) live" is normalized away, so these record the same on a
  // box with real Editors running and on a clean runner.
  { id: 'pair-by-name', argv: ['pair', 'fakegame'], unity: [FAKE] },
  { id: 'pair-by-name-json', argv: ['--json', 'pair', 'fakegame'], unity: [FAKE] },
  // A relative argument means "a path that ends like this" and is never anchored
  // to the working directory: './fakegame' matches nothing (sanitize keeps the ./)
  { id: 'pair-by-path-miss', argv: ['pair', './fakegame'], unity: [FAKE], listsInstances: true },
  { id: 'pair-by-path-exact', argv: ['pair', '<PROJECT>'], unity: [FAKE] },
  { id: 'pair-by-pipe', argv: ['pair', '<PIPE>'], unity: [FAKE] },
  { id: 'pair-by-pipe-prefix', argv: ['pair', '\\\\.\\pipe\\<PIPE>'], unity: [FAKE] },
  { id: 'pair-by-legacy-bare-name', argv: ['pair', 'unity_use_fakegame'], unity: [FAKE] },
  { id: 'pair-config-dir-exists', argv: ['pair', 'fakegame'], unity: [FAKE], files: { '.unityuse/.keep': '' } },
  {
    id: 'pair-editor-facts',
    argv: ['pair', 'fakegame'],
    unity: [{
      name: 'fakegame',
      addons: [{ name: 'build-scene', description: 'Builds the garden', category: 'Scene', path: 'Assets/Addons/build-scene.ucmd' }, { name: 'probe', description: '', category: '', path: 'Assets/probe.ucmd' }],
      ping: { is_playing: true, run_in_background: false, editor_interaction_mode: 'default', package_is_link: true },
    }],
  },
  { id: 'pair-editor-facts-json', argv: ['--json', 'pair', 'fakegame'], unity: [{ name: 'fakegame', addons: [{ name: 'build-scene', description: 'Builds the garden', category: 'Scene', path: 'Assets/Addons/build-scene.ucmd' }], ping: { is_playing: true, run_in_background: false, editor_interaction_mode: 'default', package_is_link: true } }] },
  { id: 'pair-silent-editor', argv: ['pair', 'silentgame'], unity: [SILENT] },
  { id: 'pair-unknown-option', argv: ['pair', '--tokem', 'x'] },
  { id: 'pair-unknown-option-json', argv: ['--json', 'pair', '--tokem', 'x'] },

  // ── pair with no argument: the working directory decides between the live instances ──
  // (Two scripted instances, so the "only instance" shortcut never fires: it
  // could not be recorded next to real Editors.)
  { id: 'pair-cwd', argv: ['pair'], unity: [CWD_GAME, OTHER] },
  { id: 'pair-cwd-json', argv: ['--json', 'pair'], unity: [CWD_GAME, OTHER] },
  // (text only: under --json the listing sits inside a JSON string, where the
  // trimming below cannot reach it — tests/pairing.test.ts covers that message)
  { id: 'pair-ambiguous', argv: ['pair'], unity: [FAKE, OTHER], listsInstances: true },

  // ── pair: a remote Player over TCP ──
  { id: 'pair-player', argv: ['pair', '127.0.0.1:<PORT>'], unity: [PLAYER] },
  { id: 'pair-player-json', argv: ['--json', 'pair', '127.0.0.1:<PORT>'], unity: [PLAYER] },
  { id: 'pair-player-token', argv: ['pair', '127.0.0.1:<PORT>', '--token', 'secret'], unity: [LOCKED_PLAYER] },
  { id: 'pair-player-token-json', argv: ['--json', 'pair', '127.0.0.1:<PORT>', '--token', 'secret'], unity: [LOCKED_PLAYER] },
  { id: 'pair-player-token-missing', argv: ['pair', '127.0.0.1:<PORT>'], unity: [LOCKED_PLAYER] },
  { id: 'pair-player-token-wrong', argv: ['pair', '127.0.0.1:<PORT>', '--token', 'nope'], unity: [LOCKED_PLAYER] },
  { id: 'pair-player-token-missing-json', argv: ['--json', 'pair', '127.0.0.1:<PORT>'], unity: [LOCKED_PLAYER] },
  { id: 'pair-port-refused', argv: ['pair', '127.0.0.1:<CLOSED_PORT>'], closedPort: true },
  { id: 'pair-port-refused-json', argv: ['--json', 'pair', '127.0.0.1:<CLOSED_PORT>'], closedPort: true },
  // Not host:port after all — the port is out of range / the host is empty / it
  // is a Windows drive path: each falls through to the instance list
  { id: 'pair-bad-port', argv: ['pair', '127.0.0.1:99999'], unity: [FAKE], listsInstances: true },
  { id: 'pair-empty-host', argv: ['pair', ':62211'], unity: [FAKE], listsInstances: true },
  { id: 'pair-windows-drive', argv: ['pair', 'C:\\Dev'], unity: [FAKE], listsInstances: true },

  // ── commands against the paired instance ──
  // The run directory starts out paired with the scripted instance (the file `pair`
  // leaves behind), so the command reaches exactly that instance whether or not
  // real Editors are live on the box. Usage errors need no instance at all.
  { id: 'status-positional', argv: ['status', 'extra'] },
  { id: 'status-both-selectors', argv: ['status', '--task-id', 'a', '--tasks'] },
  { id: 'status-empty-task-id', argv: ['status', '--task-id', ''] },
  { id: 'status-empty-task-id-eq', argv: ['status', '--task-id='] },
  // status builds its option sets with the default comparer: names are case-sensitive here
  { id: 'status-case-sensitive-option', argv: ['status', '--TASKS'] },
  { id: 'status-unknown-option', argv: ['status', '--task', 'a'] },
  { id: 'status-unknown-option-json', argv: ['--json', 'status', '--taskid', 'a'] },
  { id: 'status-task-id-no-value', argv: ['status', '--task-id'] },
  { id: 'list-addons-unknown-option', argv: ['list_addons', '--queryy', 'x'] },
  // find_objects documents "-t|--type=<TypeName>" but its parser does not split an
  // attached value on a single-dash option: an unknown option, exactly as recorded
  { id: 'find-objects-type-attached-value', argv: ['find_objects', '-t=Button'] },
  { id: 'find-objects-no-args', argv: ['find_objects'] },
  { id: 'find-objects-bad-id', argv: ['find_objects', 'x', '--id=abc'] },
  { id: 'find-objects-bad-id-json', argv: ['--json', 'find_objects', 'x', '--id=abc'] },
  { id: 'find-objects-bad-include-inactive', argv: ['find_objects', 'x', '--include-inactive=0'] },
  { id: 'find-objects-bad-max-results', argv: ['find_objects', 'x', '--max-results=abc'] },
  // play_mode's option set uses the default comparer too
  { id: 'play-mode-action-case-sensitive', argv: ['play_mode', '--ACTION=enter'] },
  { id: 'play-mode-action-no-value', argv: ['play_mode', '--action'] },
  { id: 'play-mode-unknown-option', argv: ['play_mode', '--actoin', 'enter'] },
  { id: 'xref-no-args', argv: ['find_references'] },
  { id: 'xref-unknown-option', argv: ['find_references', 'x', '--limit', '5'] },
  { id: 'hierarchy-bad-depth', argv: ['list_hierarchy', '--depth=abc'] },
  { id: 'hierarchy-bad-depth-json', argv: ['--json', 'list_hierarchy', '--depth=1.5'] },
  // include-inactive is not a switch here: 1 / 0 are refused, only true / false parse
  { id: 'hierarchy-bad-include-inactive', argv: ['list_hierarchy', '--include-inactive=1'] },
  { id: 'hierarchy-bad-id', argv: ['list_hierarchy', '--id=x'] },
  { id: 'hierarchy-unknown-option', argv: ['list_hierarchy', '--dept', '2'] },
  { id: 'object-no-args', argv: ['get_object'] },
  { id: 'object-bad-id', argv: ['get_object', 'x', '--id=abc'] },
  { id: 'object-bad-id-json', argv: ['--json', 'get_object', '--id', '7.5'] },
  { id: 'object-unknown-option', argv: ['get_object', 'x', '--child'] },

  paired('hierarchy', ['list_hierarchy'], hierarchy(fixture('list_hierarchy'))),
  paired('hierarchy-json', ['--json', 'list_hierarchy'], hierarchy(fixture('list_hierarchy'))),
  paired('hierarchy-alias', ['lh'], hierarchy(fixture('list_hierarchy'))),
  paired('hierarchy-depth', ['list_hierarchy', 'Root', '--depth=3', '--show-id'], hierarchy(fixture('list_hierarchy'))),
  paired('hierarchy-nameless-node', ['list_hierarchy'], hierarchy(FRAMES.hierarchyNameless)),
  paired('hierarchy-nameless-node-json', ['--json', 'list_hierarchy'], hierarchy(FRAMES.hierarchyNameless)),
  paired('hierarchy-scripts-only', ['list_hierarchy', '--scripts-only'], hierarchy(FRAMES.hierarchyScriptsOnly)),
  paired('hierarchy-scripts-only-json', ['--json', 'list_hierarchy', '--scripts-only'], hierarchy(FRAMES.hierarchyScriptsOnly)),
  paired('hierarchy-prefab-info', ['list_hierarchy', '--include-prefab-info'], hierarchy(FRAMES.hierarchyPrefab)),
  paired('hierarchy-asset', ['list_hierarchy', '--asset', 'Assets/Prefabs/Player.prefab'], hierarchy(FRAMES.hierarchyAsset)),
  // An asset query whose answer is not exactly one root prints as an ordinary tree
  paired('hierarchy-asset-many-roots', ['list_hierarchy', '--asset_path=Assets/Level.prefab'], hierarchy(FRAMES.hierarchyPrefab)),
  paired('hierarchy-empty', ['list_hierarchy'], hierarchy(okFrame({ path: '/', children: [] }))),
  paired('hierarchy-empty-json', ['--json', 'list_hierarchy'], hierarchy(okFrame({ path: '/', children: [] }))),
  // The real frame Unity's listener sends when a response outgrows the protocol limit
  paired('hierarchy-too-large', ['list_hierarchy', '--depth=2'], hierarchy(fixture('list_hierarchy-depth2'))),
  paired('hierarchy-too-large-json', ['--json', 'list_hierarchy', '--depth', '2'], hierarchy(fixture('list_hierarchy-depth2'))),
  paired('hierarchy-result-error', ['list_hierarchy', 'Nope'], hierarchy(FRAMES.resultError)),
  paired('hierarchy-result-error-json', ['--json', 'list_hierarchy', 'Nope'], hierarchy(FRAMES.resultError)),
  paired('hierarchy-no-result', ['list_hierarchy'], hierarchy(FRAMES.noResult)),
  paired('hierarchy-no-result-json', ['--json', 'list_hierarchy'], hierarchy(FRAMES.noResult)),
  paired('hierarchy-result-not-object', ['list_hierarchy'], hierarchy(FRAMES.resultNotObject)),
  paired('hierarchy-result-not-object-json', ['--json', 'list_hierarchy'], hierarchy(FRAMES.resultNotObject)),

  paired('object', ['get_object', 'Cameras/FPS_Controller/MainCamera'], object(FRAMES.objectCamera)),
  // --json applies both contract transforms to this one: property_entries take the
  // place of the concatenated properties text
  paired('object-json', ['--json', 'get_object', 'Cameras/FPS_Controller/MainCamera'], object(FRAMES.objectCamera)),
  paired('object-alias', ['go', 'Cameras/FPS_Controller/MainCamera'], object(FRAMES.objectCamera)),
  paired('object-by-id', ['get_object', '--id=-429800'], object(FRAMES.objectCamera)),
  // A bare negative number is an InstanceId
  paired('object-by-negative-positional', ['get_object', '-14568'], object(FRAMES.objectCamera)),
  paired('object-children', ['get_object', 'Canvas/Menu/StartButton', '--children'], object(FRAMES.objectChildren)),
  // children_summary is renamed to children under --json
  paired('object-children-json', ['--json', 'get_object', 'Canvas/Menu/StartButton', '--children'], object(FRAMES.objectChildren)),
  paired('object-props', ['get_object', 'Root/Player', '--props=localPosition,move Speed', '--include-prefab-info'], object(FRAMES.objectPropsFilter)),
  paired('object-props-json', ['--json', 'get_object', 'Root/Player', '--props=localPosition,move Speed'], object(FRAMES.objectPropsFilter)),
  // Blank entries and surrounding space in --props are dropped
  paired('object-props-spaced', ['get_object', 'Root/Player', '--props', ' localPosition , ,move Speed,'], object(FRAMES.objectPropsFilter)),
  paired('object-prefab-overrides', ['get_object', 'Level/Walls', '--include-prefab-overrides'], object(FRAMES.objectPrefab)),
  paired('object-prefab-overrides-json', ['--json', 'get_object', 'Level/Walls', '--include-prefab-overrides'], object(FRAMES.objectPrefab)),
  paired('object-prefab-nested', ['get_object', 'Level/Walls/Inner', '--include-prefab-overrides'], object(FRAMES.objectPrefabNested)),
  paired('object-scriptable', ['get_object', '--asset=Assets/Data/ItemDatabase.asset'], object(FRAMES.objectScriptable)),
  paired('object-scriptable-json', ['--json', 'get_object', '--asset_path', 'Assets/Data/ItemDatabase.asset'], object(FRAMES.objectScriptable)),
  paired('object-nested-envelope', ['get_object', 'Wrapped'], object(FRAMES.objectNested)),
  paired('object-nested-envelope-json', ['--json', 'get_object', 'Wrapped'], object(FRAMES.objectNested)),
  paired('object-result-error', ['get_object', 'Nope'], object(FRAMES.resultError)),
  paired('object-result-error-json', ['--json', 'get_object', 'Nope'], object(FRAMES.resultError)),
  paired('object-legacy-error', ['get_object', 'Nope'], object(legacyErrorFrame('Object not found at path: Nope'))),
  paired('object-legacy-error-json', ['--json', 'get_object', 'Nope'], object(legacyErrorFrame('Object not found at path: Nope'))),
  paired('object-no-result', ['get_object', 'x'], object(FRAMES.noResult)),
  paired('object-no-result-json', ['--json', 'get_object', 'x'], object(FRAMES.noResult)),

  paired('status', ['status'], status(fixture('status'))),
  paired('status-json', ['--json', 'status'], status(fixture('status'))),
  paired('status-task', ['status', '--task-id', 'task_refresh_7f3a'], status(FRAMES.statusTask)),
  paired('status-task-failed', ['status', '--task-id', 'task_usl_e4d2'], status(FRAMES.statusTaskFailed)),
  paired('status-task-json', ['--json', 'status', '--task-id', 'task_refresh_7f3a'], status(FRAMES.statusTask)),
  paired('status-task-missing', ['status', '--task-id', 'nope'], status(fixture('status-task-missing'))),
  paired('status-tasks', ['status', '--tasks'], status(FRAMES.statusTasks)),
  paired('status-tasks-empty', ['status', '--tasks'], status(FRAMES.statusTasksEmpty)),
  paired('status-tasks-json', ['--json', 'status', '--tasks'], status(FRAMES.statusTasks)),
  // A switch recorded as "false" still selects the list — the command asks only whether it is there
  paired('status-switch-false-still-lists', ['status', '--tasks=false'], status(FRAMES.statusTasks)),
  paired('status-player', ['status'], status(FRAMES.statusPlayer)),
  paired('status-player-json', ['--json', 'status'], status(FRAMES.statusPlayer)),
  paired('status-player-degraded', ['status'], status(FRAMES.statusPlayerDegraded)),
  paired('status-compile-failed', ['status'], status(FRAMES.statusCompileFailed)),
  paired('status-unavailable', ['status'], status(FRAMES.statusUnavailable)),
  paired('status-tricky', ['status'], status(FRAMES.statusTricky)),
  paired('status-tricky-json', ['--json', 'status'], status(FRAMES.statusTricky)),
  // The three failure shapes, in text mode and lifted into the envelope
  paired('status-legacy-error', ['status'], status(legacyErrorFrame('Object not found at path: No/Such'))),
  paired('status-legacy-error-json', ['--json', 'status'], status(legacyErrorFrame('Object not found at path: No/Such'))),
  paired('status-too-large-json', ['--json', 'status'], status(fixture('list_hierarchy-depth2'))),
  paired('status-dirty-scene', ['status'], status(dirtySceneFrame('status'))),
  paired('status-dirty-scene-json', ['--json', 'status'], status(dirtySceneFrame('status'))),
  paired('status-result-error', ['status'], status(FRAMES.resultError)),
  paired('status-result-error-json', ['--json', 'status'], status(FRAMES.resultError)),
  paired('status-no-result', ['status'], status(FRAMES.noResult)),
  paired('status-no-result-json', ['--json', 'status'], status(FRAMES.noResult)),
  paired('status-result-not-object', ['status'], status(FRAMES.resultNotObject)),
  paired('status-result-not-object-json', ['--json', 'status'], status(FRAMES.resultNotObject)),
  paired('status-garbage', ['status'], answering({ status: 'garbage' })),
  paired('status-garbage-json', ['--json', 'status'], answering({ status: 'garbage' })),
  // The instance closes the connection after the command went out: reported, never retried
  paired('status-closed', ['status'], answering({ status: 'close' })),
  paired('status-closed-json', ['--json', 'status'], answering({ status: 'close' })),

  paired('addons', ['list_addons'], addons(fixture('list_addons'))),
  paired('addons-json', ['--json', 'list_addons'], addons(fixture('list_addons'))),
  paired('addons-alias', ['addons'], addons(fixture('list_addons'))),
  paired('addons-query', ['list_addons', '--query', 'create'], addons(fixture('list_addons'))),
  paired('addons-query-short', ['addons', '-q', 'create'], addons(fixture('list_addons'))),
  paired('addons-query-eq', ['list_addons', '--query=create'], addons(fixture('list_addons'))),
  paired('addons-empty', ['list_addons'], addons(FRAMES.addonsEmpty)),
  paired('addons-edge', ['list_addons'], addons(FRAMES.addonsEdge)),
  paired('addons-edge-json', ['--json', 'list_addons'], addons(FRAMES.addonsEdge)),
  paired('addons-no-list', ['list_addons'], addons(FRAMES.noAddons)),
  paired('addons-no-list-json', ['--json', 'list_addons'], addons(FRAMES.noAddons)),
  // No `result` at all is "unexpected response format"; a result that is no object
  // refuses the property read, and that reads "failed to parse" — with the C# exception's text
  paired('addons-no-result', ['list_addons'], addons(FRAMES.noResult)),
  paired('addons-no-result-json', ['--json', 'list_addons'], addons(FRAMES.noResult)),
  paired('addons-result-not-object', ['list_addons'], addons(FRAMES.resultNotObject)),
  paired('addons-result-not-object-json', ['--json', 'list_addons'], addons(FRAMES.resultNotObject)),

  paired('refresh', ['refresh_assets'], refresh(FRAMES.refreshStub)),
  paired('refresh-json', ['--json', 'refresh_assets'], refresh(FRAMES.refreshStub)),
  paired('refresh-alias', ['refresh'], refresh(FRAMES.refreshStub)),
  paired('refresh-no-note', ['refresh_assets'], refresh(FRAMES.refreshStubNoNote)),
  // The shape check comes before anything is printed, under --json too
  paired('refresh-blank-task-id', ['refresh_assets'], refresh(okFrame({ success: true, task_id: '', message: 'm', script_compile: { state: 'up_to_date' } }))),
  paired('refresh-blank-task-id-json', ['--json', 'refresh_assets'], refresh(okFrame({ success: true, task_id: '  ', message: 'm', script_compile: { state: 'up_to_date' } }))),
  paired('refresh-result-not-success', ['refresh_assets'], refresh(okFrame({ success: false, message: 'refused: a refresh is already running' }))),
  paired('refresh-result-not-success-json', ['--json', 'refresh_assets'], refresh(okFrame({ success: false, message: 'refused: a refresh is already running' }))),
  paired('refresh-no-compile', ['refresh_assets'], refresh(okFrame({ success: true, task_id: 'task_refresh_1', message: 'm' }))),
  paired('refresh-no-compile-json', ['--json', 'refresh_assets'], refresh(okFrame({ success: true, task_id: 'task_refresh_1', message: 'm' }))),
  // A top-level failure is reported by the response check, before --json gets to echo: the
  // envelope goes to stderr and stdout stays empty — unlike status, which echoes first
  paired('refresh-dirty-scene', ['refresh_assets'], refresh(dirtySceneFrame('refresh_assets'))),
  paired('refresh-dirty-scene-json', ['--json', 'refresh_assets'], refresh(dirtySceneFrame('refresh_assets'))),
  paired('refresh-legacy-error', ['refresh_assets'], refresh(fixture('list_hierarchy-inactive'))),
  paired('refresh-legacy-error-json', ['--json', 'refresh_assets'], refresh(fixture('list_hierarchy-inactive'))),

  paired('play-mode-toggle', ['play_mode'], play(FRAMES.playModeStub)),
  paired('play-mode-toggle-json', ['--json', 'play_mode'], play(FRAMES.playModeStub)),
  paired('play-mode-alias', ['play'], play(FRAMES.playModeStub)),
  paired('play-mode-enter', ['play_mode', '--action=enter'], play(FRAMES.playModeStub)),
  paired('play-mode-exit', ['play_mode', '--action', 'exit'], play(FRAMES.playModeStub)),
  // A response without a result has nothing to say
  paired('play-mode-no-result', ['play_mode'], play(FRAMES.playModeNoResult)),
  paired('play-mode-no-result-json', ['--json', 'play_mode'], play(FRAMES.playModeNoResult)),
  paired('play-mode-result-not-object', ['play_mode'], play(FRAMES.playModeResultNotObject)),
  paired('play-mode-result-not-object-json', ['--json', 'play_mode'], play(FRAMES.playModeResultNotObject)),
  paired('play-mode-dirty-scene', ['play_mode'], play(dirtySceneFrame('play_mode'))),
  paired('play-mode-dirty-scene-json', ['--json', 'play_mode'], play(dirtySceneFrame('play_mode'))),

  paired('find-objects-name', ['find_objects', 'Camera'], find(fixture('find_objects-camera'))),
  paired('find-objects-name-json', ['--json', 'find_objects', 'Camera'], find(fixture('find_objects-camera'))),
  paired('find-objects-type', ['find_objects', '-t', 'Light'], find(fixture('find_objects-light'))),
  paired('find-objects-type-eq', ['find_objects', '--type=Light'], find(fixture('find_objects-light'))),
  paired('find-objects-none', ['find_objects', 'zzz_never_zzz'], find(fixture('find_objects-none'))),
  paired('find-objects-none-json', ['--json', 'find_objects', 'zzz_never_zzz'], find(fixture('find_objects-none'))),
  paired('find-objects-all-filters', ['find_objects', 'Main', '-t', 'Camera', '-p', 'Cameras', '--id', '-14568', '--include-inactive=false', '--max-results=10', '-r'], find(fixture('find_objects-camera'))),
  paired('find-objects-instance-id-alias', ['find_objects', 'Button', '--instance_id=12345', '--max_results', '5'], find(fixture('find_objects-none'))),
  paired('find-objects-result-error', ['find_objects', 'Nope'], find(FRAMES.resultError)),
  paired('find-objects-result-error-json', ['--json', 'find_objects', 'Nope'], find(FRAMES.resultError)),
  paired('find-objects-legacy-error', ['find_objects', 'Nope'], find(legacyErrorFrame('Object not found with instance_id: 12345'))),
  paired('find-objects-legacy-error-json', ['--json', 'find_objects', 'Nope'], find(legacyErrorFrame('Object not found with instance_id: 12345'))),
  paired('find-objects-no-result', ['find_objects', 'x'], find(FRAMES.noResult)),
  paired('find-objects-no-result-json', ['--json', 'find_objects', 'x'], find(FRAMES.noResult)),
  paired('find-objects-result-not-object', ['find_objects', 'x'], find(FRAMES.resultNotObject)),
  paired('find-objects-garbage', ['find_objects', 'x'], answering({ find_objects: 'garbage' })),
  paired('find-objects-garbage-json', ['--json', 'find_objects', 'x'], answering({ find_objects: 'garbage' })),

  paired('xref-path', ['find_references', 'Cameras/FPS_Controller/MainCamera'], xref(FRAMES.references)),
  paired('xref-path-json', ['--json', 'find_references', 'Cameras/FPS_Controller/MainCamera'], xref(FRAMES.references)),
  // Unquoted words are one path
  paired('xref-alias', ['xref', 'Main', 'Camera'], xref(FRAMES.references)),
  paired('xref-by-id', ['find_references', '--id=12345'], xref(FRAMES.references)),
  paired('xref-truncated', ['find_references', 'Canvas', '--max', '20'], xref(FRAMES.referencesTruncated)),
  paired('xref-truncated-json', ['--json', 'find_references', 'Canvas', '--max_results=20'], xref(FRAMES.referencesTruncated)),
  // find_references reads --id and --max leniently: a value that is not an integer leaves the default
  paired('xref-lenient-values', ['find_references', 'Canvas', '--max=abc', '--id', 'xyz'], xref(FRAMES.references)),
  paired('xref-result-error', ['find_references', 'Nope'], xref(FRAMES.resultError)),
  paired('xref-result-error-json', ['--json', 'find_references', 'Nope'], xref(FRAMES.resultError)),
  paired('xref-legacy-error', ['find_references', 'Nope'], xref(legacyErrorFrame('Object not found at path: Nope'))),
  paired('xref-no-result', ['find_references', 'x'], xref(FRAMES.noResult)),
  paired('xref-no-result-json', ['--json', 'find_references', 'x'], xref(FRAMES.noResult)),

  ...HELP_PER_COMMAND,
]
