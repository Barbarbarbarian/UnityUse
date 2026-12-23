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
import type { FakeBehavior, FakeInstance, ScriptedSequence } from './fake-unity.ts'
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
  /** What is piped to the engine's stdin (same placeholders). Absent: stdin is the null device. */
  readonly stdin?: string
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
const answering = (respond: Readonly<Record<string, string | FakeBehavior | ScriptedSequence>>): FakeInstance => ({ ...FAKE, respond })

/** A command run in a directory that is already paired with the scripted instance,
 * with further files in place and (for execute_stdin) code on stdin. A file of the
 * same name as the pairing overrides it — a TCP pairing is written differently. */
function pairedCase(
  id: string,
  argv: readonly string[],
  instance: FakeInstance,
  extra: { readonly files?: Readonly<Record<string, string>>; readonly stdin?: string } = {},
): GoldenCase {
  return {
    id,
    argv,
    unity: [instance],
    files: { '.unityuse/connection': SAVED, ...extra.files },
    ...(extra.stdin === undefined ? {} : { stdin: extra.stdin }),
  }
}

/** A command run in a directory that is already paired with the scripted instance. */
function paired(id: string, argv: readonly string[], instance: FakeInstance): GoldenCase {
  return pairedCase(id, argv, instance)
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
const script = (frame: string): FakeInstance => answering({ execute_script: frame })
// execute_stdin is execute_code on the wire
const code = (frame: string): FakeInstance => answering({ execute_code: frame })
const logs = (frame: string | ScriptedSequence): FakeInstance => answering({ get_logs: frame })
const scanTests = (frame: string): FakeInstance => answering({ scan_test: frame })
const runTests = (frame: string): FakeInstance => answering({ run_tests: frame })
const click = (frame: string): FakeInstance => answering({ click_ui: frame })
const fill = (frame: string): FakeInstance => answering({ fill_inputfield: frame })
const usl = (frame: string): FakeInstance => answering({ run_usl: frame })
const shot = (frame: string): FakeInstance => answering({ capture_screenshot: frame })
const profile = (frame: string): FakeInstance => answering({ profile_analyze: frame })

/** A --code-b64 payload: the UTF-8 base64 of the code, as any caller would spell it. */
const base64 = (text: string): string => Buffer.from(text, 'utf-8').toString('base64')
const B64_CODE = 'var 名 = "灯 😀";\nlog("said \\"hi\\" \\\\ twice");\nreturn 名;\n'
/** The same payload as a copy-paste leaves it: a line break and indentation every few characters. */
const wrapped = (payload: string): string => payload.replace(/.{12}/g, '$&\n  ')
/** The floor of a wait: a timestamp well before the scripted entries. */
const SINCE = '2026-01-02T03:04:00.0000000+00:00'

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
  // NU-190 triage, other branch: the probe pinned to "a Unity process is live"
  // (the rig pins it to '0' otherwise). The non-matching query keeps this
  // deterministic on machines with real editors; pair / auto-pair reuse the same
  // strings but their none-branches see real pipes, so they cannot be goldened.
  { id: 'scan-none-unity-running', argv: ['scan', 'zzz-no-such-instance'], env: { UNITYUSE_TEST_UNITY_RUNNING: '1' } },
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
  // The same path in the POSIX drive-letter spelling (Git Bash / WSL entrances
  // without an MSYS conversion layer produce it): a second reading of the argument
  { id: 'pair-posix-path', argv: ['pair', '<PROJECT-POSIX>'], unity: [FAKE] },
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
  // An addon with parameters. The result is the engine's own model serialized
  // (snake_case all the way down: default_value), not the ping frame passed through
  {
    id: 'pair-addon-params-json',
    argv: ['--json', 'pair', 'fakegame'],
    unity: [{
      name: 'fakegame',
      addons: [
        {
          path: 'Assets/Addons/build-scene.ucmd',
          name: 'build-scene',
          description: 'Builds the garden',
          category: 'Scene',
          parameters: [
            { name: 'level', type: 'int', default_value: '3', description: 'How deep to build' },
            { name: 'quiet', type: 'bool' },
            { name: 'label', type: 'string', default_value: null, description: null },
          ],
        },
        { path: 'Assets/probe.ucmd', name: 'probe', description: '', category: '', parameters: [] },
        { description: null },
      ],
    }],
  },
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
  // Single-dash options take the same =value split as the double-dash spelling
  // (the usage line documents -t=<TypeName>; it used to be refused as unknown).
  // Both spellings reach the connection now — each against its scripted instance,
  // like every case whose outcome depends on what Unity answers.
  paired('find-objects-type-attached-value', ['find_objects', '-t=Button'], find(fixture('find_objects-light'))),
  paired('find-objects-single-dash-bool-eq', ['find_objects', 'Camera', '-r=true'], find(fixture('find_objects-camera'))),
  { id: 'find-objects-single-dash-unknown-eq', argv: ['find_objects', '-q=1'] },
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

  // ── execute_script / execute_code / execute_stdin ──
  // The three print a finished script the same way, so the result's shapes are walked
  // through execute_script; the other two are checked on what is theirs — how the
  // code arrives, what stdin makes of itself.
  paired('exec-script', ['execute_script', 'Assets/Addons/create_cube.ucmd'], script(FRAMES.scriptDone)),
  paired('exec-script-json', ['--json', 'execute_script', 'Assets/Addons/create_cube.ucmd'], script(FRAMES.scriptDone)),
  paired('exec-script-alias', ['exec', 'Assets/Addons/create_cube.ucmd'], script(FRAMES.scriptDone)),
  paired('exec-script-quiet', ['execute_script', 'probe.ucmd'], script(FRAMES.scriptQuiet)),
  paired('exec-script-full', ['execute_script', 'build.ucmd'], script(FRAMES.scriptFull)),
  paired('exec-script-full-json', ['--json', 'execute_script', 'build.ucmd'], script(FRAMES.scriptFull)),
  paired('exec-script-returned-text', ['execute_script', 'x'], script(FRAMES.scriptReturnedText)),
  // the camelCase spelling of the key is read too
  paired('exec-script-returned-camel', ['execute_script', 'x'], script(FRAMES.scriptReturnedCamel)),
  // A script-level failure leaves exit code 1 — under --json too, where the frame is echoed as it came
  paired('exec-script-failed', ['execute_script', 'Assets/Addons/broken.ucmd'], script(FRAMES.scriptFailed)),
  paired('exec-script-failed-json', ['--json', 'execute_script', 'Assets/Addons/broken.ucmd'], script(FRAMES.scriptFailed)),
  paired('exec-script-failed-single', ['execute_script', 'x'], script(FRAMES.scriptFailedSingle)),
  paired('exec-script-failed-single-json', ['--json', 'execute_script', 'x'], script(FRAMES.scriptFailedSingle)),
  paired('exec-script-failed-bare', ['execute_script', 'x'], script(FRAMES.scriptFailedBare)),
  paired('exec-script-failed-no-verdict', ['execute_script', 'x'], script(FRAMES.scriptFailedNoVerdict)),
  paired('exec-script-failed-first-statement', ['execute_script', 'x'], script(FRAMES.scriptFailedFirstStatement)),
  // A result that is not an object, or none at all: the response itself, as its text
  paired('exec-script-result-not-object', ['execute_script', 'x'], script(FRAMES.resultNotObject)),
  paired('exec-script-result-not-object-json', ['--json', 'execute_script', 'x'], script(FRAMES.resultNotObject)),
  paired('exec-script-no-result', ['execute_script', 'x'], script(FRAMES.noResult)),
  paired('exec-script-no-result-json', ['--json', 'execute_script', 'x'], script(FRAMES.noResult)),
  paired('exec-script-garbage', ['execute_script', 'x'], answering({ execute_script: 'garbage' })),
  paired('exec-script-garbage-json', ['--json', 'execute_script', 'x'], answering({ execute_script: 'garbage' })),
  paired('exec-script-legacy-error', ['execute_script', 'x'], script(legacyErrorFrame('Script not found: Assets/Nope.ucmd'))),
  paired('exec-script-legacy-error-json', ['--json', 'execute_script', 'x'], script(legacyErrorFrame('Script not found: Assets/Nope.ucmd'))),
  paired('exec-script-dirty-scene', ['execute_script', 'x'], script(dirtySceneFrame('execute_script'))),
  paired('exec-script-dirty-scene-json', ['--json', 'execute_script', 'x'], script(dirtySceneFrame('execute_script'))),
  paired('exec-script-closed', ['execute_script', 'x'], answering({ execute_script: 'close' })),
  paired('exec-script-closed-json', ['--json', 'execute_script', 'x'], answering({ execute_script: 'close' })),

  paired('exec-script-context', ['execute_script', 'create_cube.ucmd', '--context', 'Root/MyObject'], script(FRAMES.scriptDone)),
  paired('exec-script-context-alias-eq', ['execute_script', 'create_cube.ucmd', '--context_object_path=Root/MyObject'], script(FRAMES.scriptDone)),
  paired('exec-script-context-empty', ['execute_script', 'create_cube.ucmd', '--context', ''], script(FRAMES.scriptDone)),
  paired('exec-script-delete', ['execute_script', 'temp.ucmd', '--delete-on-success'], script(FRAMES.scriptDone)),
  paired('exec-script-delete-false', ['execute_script', 'temp.ucmd', '--delete_on_success=false'], script(FRAMES.scriptDone)),
  { id: 'exec-script-bad-switch', argv: ['execute_script', 'temp.ucmd', '--delete-on-success=maybe'] },
  // --timeout is the client's wait: only its bounds show, in an error
  { id: 'exec-script-bad-timeout-zero', argv: ['execute_script', 'x', '--timeout=0'] },
  { id: 'exec-script-bad-timeout-high', argv: ['--json', 'execute_script', 'x', '--timeout', '3601'] },
  { id: 'exec-script-bad-timeout-text', argv: ['execute_script', 'x', '--timeout=soon'] },
  { id: 'exec-script-no-path', argv: ['execute_script', '--delete-on-success'] },
  { id: 'exec-script-no-path-json', argv: ['--json', 'execute_script', '--context', 'Root'] },
  { id: 'exec-script-unknown-option', argv: ['execute_script', 'x', '--contex', 'Root'] },

  // --args: an object of arguments goes on the wire as it came …
  paired('exec-script-args', ['execute_script', 'create_game_object.ucmd', '--args', '{"name":"Enemy","position":{"x":10,"y":0,"z":5},"count":1.50,"tags":["a","b"]}'], script(FRAMES.scriptDone)),
  paired('exec-script-args-eq', ['execute_script', 'x', '--args={"name":"Enemy"}'], script(FRAMES.scriptDone)),
  // … also in the shapes a shell hands over: the outer quotes PowerShell left, backslash-escaped inner quotes
  paired('exec-script-args-single-quoted', ['execute_script', 'x', '--args', '\'{"name":"Enemy"}\''], script(FRAMES.scriptDone)),
  paired('exec-script-args-escaped', ['execute_script', 'x', '--args', '{\\"name\\":\\"Enemy\\"}'], script(FRAMES.scriptDone)),
  paired('exec-script-args-double-quoted-escaped', ['execute_script', 'x', '--args', '"{\\"name\\":\\"Enemy\\"}"'], script(FRAMES.scriptDone)),
  paired('exec-script-args-spaced', ['execute_script', 'x', '--args', ' { "spaced" : 1 } '], script(FRAMES.scriptDone)),
  // A repeated key keeps its first place and takes its last value; a JSON null is no arguments
  paired('exec-script-args-duplicate-key', ['execute_script', 'x', '--args', '{"a":1,"b":0,"a":{"x":9}}'], script(FRAMES.scriptDone)),
  paired('exec-script-args-null', ['execute_script', 'x', '--args', 'null'], script(FRAMES.scriptDone)),
  paired('exec-script-args-empty', ['execute_script', 'x', '--args', ''], script(FRAMES.scriptDone)),
  // A lone quote: only a pair is stripped — the quote itself reaches the JSON parser
  // and its usage error (it used to crash the C# engine)
  { id: 'exec-script-args-lone-quote-double', argv: ['execute_script', 'x', '--args', '"'] },
  { id: 'exec-script-args-lone-quote-single', argv: ['execute_script', 'x', '--args', "'"] },
  // Not an object of arguments: reported with what was received, and nothing is sent
  // (how the parser words its refusal is the engine's)
  paired('exec-script-args-array', ['execute_script', 'x', '--args', '[1,2]'], script(FRAMES.scriptDone)),
  paired('exec-script-args-array-json', ['--json', 'execute_script', 'x', '--args', '[1,2]'], script(FRAMES.scriptDone)),
  paired('exec-script-args-number', ['execute_script', 'x', '--args', '12.5'], script(FRAMES.scriptDone)),
  paired('exec-script-args-unterminated', ['execute_script', 'x', '--args', '{"a":'], script(FRAMES.scriptDone)),
  paired('exec-script-args-trailing-comma', ['execute_script', 'x', '--args', '\'{"a":1,}\''], script(FRAMES.scriptDone)),
  // (A lone quote as --args — `--args '"'` — is no golden: the C# engine crashes on
  // it, an internal error with exit code 2; this engine reports the invalid JSON
  // instead, with the same exit code. tests/scriptTools.test.ts holds the case.)

  // --args-file wins over --args (its JSON never passes a command line); a byte-order mark is consumed
  pairedCase('exec-script-args-file', ['execute_script', 'x', '--args-file', 'args/arguments.json', '--args', '{"from":"arg"}'], script(FRAMES.scriptDone), {
    files: { 'args/arguments.json': '\uFEFF{ "from" : "file", "nested": { "x" : 1.50 } }\n' },
  }),
  pairedCase('exec-script-args-file-underscore', ['execute_script', 'x', '--args_file=args.json'], script(FRAMES.scriptDone), { files: { 'args.json': '{"from":"file"}' } }),
  pairedCase('exec-script-args-file-empty', ['execute_script', 'x', '--args-file', 'empty.json', '--args', '{"from":"arg"}'], script(FRAMES.scriptDone), { files: { 'empty.json': '' } }),
  pairedCase('exec-script-args-file-not-object', ['execute_script', 'x', '--args-file', 'args.json'], script(FRAMES.scriptDone), { files: { 'args.json': '[1]' } }),
  // An empty --args-file value is no file at all: --args is read
  paired('exec-script-args-file-empty-value', ['execute_script', 'x', '--args-file', '', '--args', '{"from":"arg"}'], script(FRAMES.scriptDone)),
  // (how the OS words a file error is the engine's)
  { id: 'exec-script-args-file-missing', argv: ['execute_script', 'x', '--args-file', 'no-such-file.json'] },
  { id: 'exec-script-args-file-missing-json', argv: ['--json', 'execute_script', 'x', '--args-file', 'no-such-file.json'] },
  { id: 'exec-script-args-file-directory', argv: ['execute_script', 'x', '--args-file', '.'] },
  { id: 'exec-script-args-file-directory-json', argv: ['--json', 'execute_script', 'x', '--args-file', '.'] },

  // ── execute_code ──
  paired('exec-code', ['execute_code', '--code', 'log(1 + 2);'], code(FRAMES.scriptDone)),
  paired('exec-code-json', ['--json', 'execute_code', '--code', 'log(1 + 2);'], code(FRAMES.scriptDone)),
  paired('exec-code-code-eq', ['execute_code', '--code=log(1 + 2);'], code(FRAMES.scriptDone)),
  paired('exec-code-positional', ['execute_code', 'var v = 3; return v * 2;'], code(FRAMES.scriptDone)),
  // --code wins over the positional; a second positional is nobody's
  paired('exec-code-code-over-positional', ['execute_code', 'a', '--code', 'b', 'c'], code(FRAMES.scriptDone)),
  paired('exec-code-quotes', ['execute_code', '--code', 'log("said \\"hi\\" \\\\ twice");'], code(FRAMES.scriptDone)),
  paired('exec-code-b64', ['execute_code', '--code-b64', base64(B64_CODE)], code(FRAMES.scriptDone)),
  paired('exec-code-b64-wrapped', ['execute_code', '--code-b64', wrapped(base64(B64_CODE))], code(FRAMES.scriptDone)),
  paired('exec-code-b64-underscore', ['execute_code', '--code_b64', base64('log(1 + 2);')], code(FRAMES.scriptDone)),
  // --code-b64 wins when both are given: it is the form that cannot be mangled
  paired('exec-code-b64-over-code', ['execute_code', '--code', 'log("mangled");', '--code-b64', base64('log("trusted");')], code(FRAMES.scriptDone)),
  // The bits before the padding are not checked; bytes that are not UTF-8 read as the replacement character
  paired('exec-code-b64-non-canonical', ['execute_code', '--code-b64', 'Zm9='], code(FRAMES.scriptDone)),
  paired('exec-code-b64-invalid-utf8', ['execute_code', '--code-b64', '/w=='], code(FRAMES.scriptDone)),
  // Anything else is refused, with the one message the decoder has
  { id: 'exec-code-b64-bad-padding', argv: ['execute_code', '--code-b64', 'Zm9v='] },
  { id: 'exec-code-b64-bad-padding-inside', argv: ['execute_code', '--code-b64', 'AB=C'] },
  { id: 'exec-code-b64-bad-character', argv: ['execute_code', '--code-b64', 'Zm9v_'] },
  { id: 'exec-code-b64-bad-length', argv: ['execute_code', '--code-b64', 'Zm9vY'] },
  { id: 'exec-code-b64-bad-json', argv: ['--json', 'execute_code', '--code-b64', 'A'] },
  // An empty payload is empty code: the missing-code report, nothing about base64
  { id: 'exec-code-b64-empty', argv: ['execute_code', '--code-b64='] },
  { id: 'exec-code-b64-empty-json', argv: ['--json', 'execute_code', '--code-b64', ''] },
  { id: 'exec-code-missing', argv: ['execute_code', '--context', 'Root'] },
  { id: 'exec-code-missing-empty', argv: ['execute_code', ''] },
  { id: 'exec-code-missing-json', argv: ['--json', 'execute_code', '--timeout=30'] },
  { id: 'exec-code-unknown-option', argv: ['execute_code', '--b64', 'x'] },
  { id: 'exec-code-bad-timeout', argv: ['execute_code', '--code', 'x', '--timeout=3601'] },
  paired('exec-code-context-args', ['execute_code', 'log(1);', '--context', 'Root/Player', '--args', '{"hp":5}'], code(FRAMES.scriptDone)),
  pairedCase('exec-code-args-file', ['execute_code', '--code', 'log(1);', '--args-file', 'a.json'], code(FRAMES.scriptDone), { files: { 'a.json': '{"hp":5}' } }),
  { id: 'exec-code-args-bad', argv: ['execute_code', '--code', 'log(1);', '--args', '12'] },
  paired('exec-code-failed', ['execute_code', '--code', 'x'], code(FRAMES.scriptFailed)),
  paired('exec-code-failed-json', ['--json', 'execute_code', '--code', 'x'], code(FRAMES.scriptFailed)),
  paired('exec-code-quiet', ['execute_code', '--code', 'x'], code(FRAMES.scriptQuiet)),
  paired('exec-code-no-result', ['execute_code', '--code', 'x'], code(FRAMES.noResult)),
  paired('exec-code-closed', ['execute_code', '--code', 'x'], answering({ execute_code: 'close' })),

  // ── execute_stdin ──
  pairedCase('exec-stdin', ['execute_stdin'], code(FRAMES.scriptDone), { stdin: B64_CODE }),
  pairedCase('exec-stdin-json', ['--json', 'execute_stdin'], code(FRAMES.scriptDone), { stdin: 'log(1 + 2);' }),
  // the code is sent as it came: line endings, indentation and all
  pairedCase('exec-stdin-crlf', ['execute_stdin'], code(FRAMES.scriptDone), { stdin: 'log(1);\r\nlog(2);\r\n' }),
  pairedCase('exec-stdin-untrimmed', ['execute_stdin'], code(FRAMES.scriptDone), { stdin: '\n\n  log(1);  \n' }),
  pairedCase('exec-stdin-flags', ['execute_stdin', '--context', 'Root/Player', '--args', '{"hp":5}', '--timeout=120'], code(FRAMES.scriptDone), { stdin: 'log(1);' }),
  // A byte-order mark is not whitespace: on its own it is code
  pairedCase('exec-stdin-bom-only', ['execute_stdin'], code(FRAMES.scriptDone), { stdin: '\uFEFF' }),
  pairedCase('exec-stdin-failed', ['execute_stdin'], code(FRAMES.scriptFailedSingle), { stdin: 'log(nope);' }),
  // Nothing piped — the null device — or only whitespace
  { id: 'exec-stdin-null-stdin', argv: ['execute_stdin'] },
  { id: 'exec-stdin-empty', argv: ['execute_stdin'], stdin: '' },
  { id: 'exec-stdin-empty-json', argv: ['--json', 'execute_stdin'], stdin: '' },
  { id: 'exec-stdin-whitespace', argv: ['execute_stdin'], stdin: ' \t\r\n\u0085\u3000' },
  // stdin is read before the flags are judged
  { id: 'exec-stdin-bad-timeout', argv: ['execute_stdin', '--timeout=0'], stdin: 'log(1);' },
  { id: 'exec-stdin-args-bad', argv: ['execute_stdin', '--args', '12'], stdin: 'log(1);' },
  { id: 'exec-stdin-unknown-option', argv: ['execute_stdin', '--code', 'x'] },

  // ── get_logs ──
  paired('logs', ['get_logs'], logs(fixture('get_logs-5'))),
  paired('logs-json', ['--json', 'get_logs'], logs(fixture('get_logs-5'))),
  paired('logs-alias', ['logs'], logs(fixture('get_logs-5'))),
  paired('logs-alias-json', ['--json', 'logs'], logs(fixture('get_logs-5'))),
  paired('logs-none', ['get_logs'], logs(fixture('get_logs-nomatch'))),
  // Unity's complaint about the pattern sits in the result; text mode surfaces it
  // (the same three-shape detection --json normalizes with) instead of an empty list
  paired('logs-bad-regex', ['get_logs', '--filter=['], logs(fixture('get_logs-badregex'))),
  paired('logs-bad-regex-json', ['--json', 'get_logs', '--filter=['], logs(fixture('get_logs-badregex'))),
  // The reload anchor goes to Unity as it is written; the answer is ordinary entries
  paired('logs-since-reload', ['get_logs', '--since=reload', '--level=error'], logs(FRAMES.logsLevels)),
  paired('logs-levels', ['get_logs'], logs(FRAMES.logsLevels)),
  paired('logs-levels-json', ['--json', 'get_logs'], logs(FRAMES.logsLevels)),
  paired('logs-requested-too-many', ['get_logs', '--count=2000'], logs(FRAMES.logsRequestedTooMany)),
  paired('logs-odd-counts', ['get_logs'], logs(FRAMES.logsOddCounts)),
  paired('logs-no-logs', ['get_logs'], logs(FRAMES.logsNoLogs)),
  paired('logs-no-logs-json', ['--json', 'get_logs'], logs(FRAMES.logsNoLogs)),
  paired('logs-all-flags', ['get_logs', '--count=10', '--level=error', '--filter=NullReference', '--exclude=audio listener|EventSystems', '--since=2026-07-22T15:04:05.1234567+08:00'], logs(fixture('get_logs-5'))),
  paired('logs-flags-spaced', ['get_logs', '--count', '0', '--level', 'warning'], logs(fixture('get_logs-nomatch'))),
  { id: 'logs-bad-count', argv: ['get_logs', '--count=abc'] },
  { id: 'logs-bad-count-json', argv: ['--json', 'get_logs', '--count', '1.5'] },
  { id: 'logs-unknown-option', argv: ['get_logs', '--levl=error'] },
  // The reader's exception escapes the command; the entry before it was printed already
  paired('logs-entry-not-object', ['get_logs'], logs(FRAMES.logsEntryNotObject)),
  paired('logs-result-not-object', ['get_logs'], logs(FRAMES.resultNotObject)),
  paired('logs-result-not-object-json', ['--json', 'get_logs'], logs(FRAMES.resultNotObject)),
  paired('logs-no-result', ['get_logs'], logs(FRAMES.noResult)),
  paired('logs-no-result-json', ['--json', 'get_logs'], logs(FRAMES.noResult)),
  paired('logs-garbage', ['get_logs'], answering({ get_logs: 'garbage' })),
  paired('logs-garbage-json', ['--json', 'get_logs'], answering({ get_logs: 'garbage' })),
  paired('logs-dirty-scene', ['get_logs'], logs(dirtySceneFrame('get_logs'))),
  paired('logs-legacy-error', ['get_logs'], logs(legacyErrorFrame('Object not found at path: Nope'))),
  paired('logs-closed', ['get_logs'], answering({ get_logs: 'close' })),

  // ── await_log ──
  // With --since every entry Unity returns is a match, at once
  paired('await-since', ['await_log', '--filter', 'run_tests finished', '--since', SINCE], logs(FRAMES.awaitMatches)),
  paired('await-since-json', ['--json', 'await_log', '--filter', 'run_tests finished', '--since', SINCE], logs(FRAMES.awaitMatches)),
  paired('await-since-count', ['await_log', '--filter=run_tests finished', `--since=${SINCE}`, '--count=1'], logs(FRAMES.awaitMatches)),
  // count 0 still returns the first match: the list is only cut once it is too long
  paired('await-since-count-zero', ['await_log', '--filter=run_tests finished', '--since', SINCE, '--count=0'], logs(FRAMES.awaitMatches)),
  paired('await-since-level-exclude', ['await_log', '--filter', 'finished', '--since', SINCE, '--level=Warning', '--exclude=noise'], logs(FRAMES.awaitMatches)),
  // Without --since the marker that is already there is the floor, and the next one is the match
  paired('await-next-occurrence', ['await_log', '--filter', 'refresh_assets finished', '--timeout=10'], logs({ first: FRAMES.awaitExisting, then: FRAMES.awaitGrown })),
  paired('await-next-occurrence-json', ['--json', 'await_log', '--filter', 'refresh_assets finished', '--timeout=10'], logs({ first: FRAMES.awaitExisting, then: FRAMES.awaitGrown })),
  // … and one that never comes is a timeout: exit 5, retryable
  paired('await-since-timeout', ['await_log', '--filter', 'never written', '--since', SINCE, '--timeout=1'], logs(FRAMES.awaitMatches)),
  paired('await-next-occurrence-timeout', ['await_log', '--filter', 'refresh_assets finished', '--timeout=1'], logs(FRAMES.awaitExisting)),
  paired('await-next-occurrence-timeout-json', ['--json', 'await_log', '--filter', 'refresh_assets finished', '--timeout=1'], logs(FRAMES.awaitExisting)),
  // The instance closes the connection on every poll: the wait runs to its deadline.
  // (How many polls fit in a second is timing — the request list keeps the first round.)
  paired('await-polls-closed', ['await_log', '--filter', 'x', '--since', SINCE, '--timeout=1'], answering({ get_logs: 'close' })),
  // The same over TCP, to a Player behind a pairing token: every poll is a fresh
  // connection through the gate (ping, auth, get_logs)
  pairedCase('await-tcp-token-polls', ['await_log', '--filter', 'x', '--since', SINCE, '--timeout=1'], { ...LOCKED_PLAYER, respond: { get_logs: 'close' } }, {
    files: { '.unityuse/connection': '{"name":"127.0.0.1:<PORT>","host":"127.0.0.1","port":<PORT>,"is_tcp":true,"token":"secret","project_path":null}' },
  }),
  // Paired with an Editor whose main loop is blocked: nothing resolves before the deadline
  paired('await-unresolvable', ['await_log', '--filter', 'x', '--timeout=1'], SILENT),
  paired('await-unresolvable-json', ['--json', 'await_log', '--filter', 'x', '--timeout=1'], SILENT),
  { id: 'await-no-filter', argv: ['await_log'] },
  { id: 'await-no-filter-json', argv: ['--json', 'await_log', '--filter='] },
  { id: 'await-bad-since', argv: ['await_log', '--filter', 'x', '--since', 'yesterday'] },
  { id: 'await-bad-since-json', argv: ['--json', 'await_log', '--filter', 'x', '--since=2026-10-30T25:00:00'] },
  { id: 'await-bad-timeout-zero', argv: ['await_log', '--filter', 'x', '--timeout=0'] },
  { id: 'await-bad-timeout-high', argv: ['await_log', '--filter', 'x', '--timeout', '601'] },
  { id: 'await-bad-timeout-text', argv: ['--json', 'await_log', '--filter', 'x', '--timeout=soon'] },
  { id: 'await-bad-count', argv: ['await_log', '--filter', 'x', '--count', 'abc'] },
  { id: 'await-unknown-option', argv: ['await_log', '--filt', 'x'] },

  // ── scan_tests / run_tests ──
  paired('scan-tests', ['scan_tests'], scanTests(FRAMES.testsScanStub)),
  paired('scan-tests-json', ['--json', 'scan_tests'], scanTests(FRAMES.testsScanStub)),
  paired('scan-tests-filters', ['scan_tests', '--assembly=MyGame.Tests', '--category=Smoke', '--test-mode=both'], scanTests(FRAMES.testsScanStub)),
  paired('scan-tests-refused', ['scan_tests', '--assembly=Nope.Tests'], scanTests(FRAMES.testsRefused)),
  paired('scan-tests-refused-json', ['--json', 'scan_tests', '--assembly=Nope.Tests'], scanTests(FRAMES.testsRefused)),
  paired('scan-tests-no-result', ['scan_tests'], scanTests(FRAMES.noResult)),
  paired('scan-tests-dirty-scene', ['scan_tests'], scanTests(dirtySceneFrame('scan_tests'))),
  { id: 'scan-tests-unknown-option', argv: ['scan_tests', '--assembl', 'x'] },
  // Any arguments are accepted; a positional is nobody's
  paired('scan-tests-extra-positional', ['scan_tests', 'extra'], scanTests(FRAMES.testsScanStub)),

  paired('run-tests', ['run_tests'], runTests(FRAMES.testsRunStub)),
  paired('run-tests-json', ['--json', 'run_tests'], runTests(FRAMES.testsRunStub)),
  paired('run-tests-filters', ['run_tests', '--assembly=MyGame.Tests', '--fixture=MyGame.PlayerTests', '--test=MyGame.PlayerTests.Moves', '--category=Fast', '--include-tool-tests', '--force'], runTests(FRAMES.testsRunStub)),
  paired('run-tests-switches-false', ['run_tests', '--include-tool-tests=false', '--force=0'], runTests(FRAMES.testsRunStub)),
  paired('run-tests-dirty-scene', ['run_tests'], runTests(dirtySceneFrame('run_tests'))),
  paired('run-tests-dirty-scene-json', ['--json', 'run_tests'], runTests(dirtySceneFrame('run_tests'))),
  // The switch is reported and the run goes on (exit code 2 stays set)
  paired('run-tests-bad-switch', ['run_tests', '--force=maybe'], runTests(FRAMES.testsRunStub)),
  { id: 'run-tests-unknown-option', argv: ['run_tests', '--fixtures', 'x'] },

  // ── click_ui, fill_input_field, run_usl ──
  // These three build their option sets with the default comparer: names are case-sensitive
  paired('click', ['click_ui', 'Canvas/Menu/StartButton'], click(FRAMES.clickDispatch)),
  paired('click-json', ['--json', 'click_ui', 'Canvas/Menu/StartButton'], click(FRAMES.clickDispatch)),
  paired('click-alias', ['click', 'Canvas/Menu/StartButton'], click(FRAMES.clickDispatch)),
  paired('click-by-id', ['click_ui', '--id=-429500'], click(FRAMES.clickDispatch)),
  // A bare negative number is an InstanceId elsewhere; here it is the path positional
  paired('click-by-negative-positional', ['click_ui', '-429500'], click(FRAMES.clickDispatch)),
  paired('click-position', ['click_ui', '--pos=960,540'], click(FRAMES.clickDispatch)),
  paired('click-position-fraction', ['click_ui', '--pos=960.5,+.5', '--button=right', '--space=Screen'], click(FRAMES.clickDispatch)),
  paired('click-switches', ['click_ui', 'Canvas/Blocked', '--no-raycast', '--require-hit=false', '--real'], click(FRAMES.clickReal)),
  paired('click-real', ['click_ui', 'Canvas/PlayBtn', '--real'], click(FRAMES.clickReal)),
  paired('click-blocked', ['click_ui', 'Canvas/Blocked', '--require-hit'], click(FRAMES.clickBlocked)),
  paired('click-blocked-json', ['--json', 'click_ui', 'Canvas/Blocked'], click(FRAMES.clickBlocked)),
  paired('click-no-verdict', ['click_ui', 'x'], click(FRAMES.clickNoVerdict)),
  paired('click-sparse', ['click_ui', 'x'], click(FRAMES.clickSparse)),
  paired('click-no-result', ['click_ui', 'x'], click(FRAMES.noResult)),
  paired('click-result-not-object', ['click_ui', 'x'], click(FRAMES.resultNotObject)),
  paired('click-garbage', ['click_ui', 'x'], answering({ click_ui: 'garbage' })),
  // NaN and an infinity parse as coordinates all right — and cannot be written as JSON
  paired('click-position-nan', ['click_ui', '--pos=NaN,5'], click(FRAMES.clickDispatch)),
  paired('click-position-overflow-json', ['--json', 'click_ui', '--pos=1e39,2'], click(FRAMES.clickDispatch)),
  { id: 'click-no-args', argv: ['click_ui'] },
  { id: 'click-no-target', argv: ['click_ui', '--button=right'] },
  { id: 'click-bad-id', argv: ['click_ui', '--id', 'abc'] },
  // The number parser's white space is the ASCII kind only: an NBSP is not white
  { id: 'click-bad-id-nbsp', argv: ['click_ui', '--id', ' 123\u00A0'] },
  { id: 'click-bad-pos', argv: ['click_ui', '--pos=960'] },
  { id: 'click-bad-pos-json', argv: ['--json', 'click_ui', '--pos=960,abc'] },
  { id: 'click-case-sensitive-option', argv: ['click_ui', 'x', '--ID=5'] },
  { id: 'click-unknown-option', argv: ['click_ui', 'x', '--buton=left'] },

  paired('fill', ['fill_input_field', 'Canvas/Dialog/NameField', '--value=Player One'], fill(FRAMES.fillChanged)),
  paired('fill-json', ['--json', 'fill_input_field', 'Canvas/Dialog/NameField', '--value=Player One'], fill(FRAMES.fillChanged)),
  paired('fill-alias', ['fill', 'Canvas/Dialog/NameField', '--value=Player One'], fill(FRAMES.fillChanged)),
  paired('fill-submit', ['fill_input_field', '--id=123456', '--value=hello', '--submit'], fill(FRAMES.fillSubmitted)),
  paired('fill-no-change', ['fill_input_field', 'Canvas/Dialog/NameField', '--value=Player One'], fill(FRAMES.fillNoChange)),
  // --value= clears the field: present and empty is a value
  paired('fill-empty-value', ['fill_input_field', 'Canvas/Dialog/NameField', '--value='], fill(FRAMES.fillChanged)),
  paired('fill-failed', ['fill_input_field', 'Canvas/Dialog/NameField', '--value=x'], fill(FRAMES.fillFailed)),
  paired('fill-failed-json', ['--json', 'fill_input_field', 'Canvas/Dialog/NameField', '--value=x'], fill(FRAMES.fillFailed)),
  { id: 'fill-no-value', argv: ['fill_input_field', 'Canvas/Dialog/NameField'] },
  { id: 'fill-no-value-json', argv: ['--json', 'fill_input_field', '--id=5'] },
  { id: 'fill-no-target', argv: ['fill_input_field', '--value=x'] },
  { id: 'fill-bad-id', argv: ['fill_input_field', 'x', '--id=1.5', '--value=x'] },
  { id: 'fill-no-args', argv: ['fill_input_field'] },
  { id: 'fill-case-sensitive-option', argv: ['fill_input_field', 'x', '--VALUE=a'] },

  paired('usl', ['run_usl', 'Temp/login.usl'], usl(FRAMES.uslStarted)),
  paired('usl-json', ['--json', 'run_usl', 'Temp/login.usl'], usl(FRAMES.uslStarted)),
  paired('usl-alias', ['usl', 'Temp/login.usl'], usl(FRAMES.uslStarted)),
  paired('usl-inline', ['run_usl', '--code=click @Canvas/HUD/StartBtn'], usl(FRAMES.uslInline)),
  paired('usl-all-flags', ['run_usl', 'spam.usl', '--timeout=120', '--no-pause', '--delete-on-success', '--backend=injected'], usl(FRAMES.uslStarted)),
  // The switches are asked only whether they are there: =false counts as given
  paired('usl-switch-false', ['run_usl', 'spam.usl', '--no-pause=false', '--delete-on-success=0'], usl(FRAMES.uslStarted)),
  // --timeout is read leniently: not an integer, not sent
  paired('usl-timeout-ignored', ['run_usl', 'spam.usl', '--timeout=soon'], usl(FRAMES.uslStarted)),
  paired('usl-lines-as-text', ['run_usl', 'spam.usl'], usl(FRAMES.uslLinesAsText)),
  paired('usl-parse-errors', ['run_usl', 'Temp/broken.usl'], usl(FRAMES.uslParseErrors)),
  paired('usl-parse-errors-json', ['--json', 'run_usl', 'Temp/broken.usl'], usl(FRAMES.uslParseErrors)),
  paired('usl-failed-bare', ['run_usl', 'x.usl'], usl(FRAMES.uslFailedBare)),
  paired('usl-no-result', ['run_usl', 'x.usl'], usl(FRAMES.noResult)),
  // --code= (empty) is a script as far as the check goes
  paired('usl-empty-code', ['run_usl', '--code='], usl(FRAMES.uslInline)),
  { id: 'usl-no-args', argv: ['run_usl'] },
  { id: 'usl-no-script', argv: ['run_usl', '--timeout=30'] },
  { id: 'usl-no-script-json', argv: ['--json', 'run_usl', '--no-pause'] },
  { id: 'usl-case-sensitive-option', argv: ['run_usl', 'x.usl', '--BACKEND=auto'] },
  { id: 'usl-unknown-option', argv: ['run_usl', 'x.usl', '--bakend=auto'] },

  // ── capture_screenshot ──
  paired('shot', ['capture_screenshot'], shot(FRAMES.shotSync)),
  paired('shot-json', ['--json', 'capture_screenshot'], shot(FRAMES.shotSync)),
  // The post-processing disclosure rides along; text mode ignores it, --json passes it through
  paired('shot-post-processing', ['capture_screenshot', '--view=game'], shot(FRAMES.shotPostProcessing)),
  paired('shot-post-processing-json', ['--json', 'capture_screenshot', '--view=game'], shot(FRAMES.shotPostProcessing)),
  paired('shot-alias', ['ss'], shot(FRAMES.shotSync)),
  paired('shot-target', ['ss', 'MainCamera', '--output=./ui.png'], shot(FRAMES.shotSync)),
  paired('shot-by-id', ['ss', '--id=12345', '--view=GAME', '--instance_id=7'], shot(FRAMES.shotSync)),
  paired('shot-grid', ['ss', '--grid'], shot(FRAMES.shotSync)),
  paired('shot-grid-spacing', ['ss', '--grid=250', '--at=960.5,540'], shot(FRAMES.shotSync)),
  paired('shot-grid-space-form', ['ss', '--grid', '50'], shot(FRAMES.shotSync)),
  // --grid followed by something that is not a number: the default spacing
  paired('shot-grid-then-option', ['ss', '--grid', '--view=game'], shot(FRAMES.shotSync)),
  paired('shot-bare-path', ['ss'], shot(FRAMES.shotBarePath)),
  paired('shot-no-path', ['ss'], shot(FRAMES.shotNoPath)),
  paired('shot-failed', ['ss'], shot(FRAMES.shotFailed)),
  paired('shot-failed-json', ['--json', 'ss'], shot(FRAMES.shotFailed)),
  paired('shot-failed-bare', ['ss'], shot(FRAMES.shotFailedBare)),
  paired('shot-failed-null-error', ['ss'], shot(FRAMES.shotFailedNullError)),
  // A scheduled capture whose file is there already
  pairedCase('shot-async-file-present', ['ss', '--view=game'], shot(FRAMES.shotAsync), { files: { 'Temp/unityuse_shot_game.png': 'not really a PNG' } }),
  // An infinity parses as a coordinate — and cannot be written as JSON
  paired('shot-at-overflow', ['ss', '--at=1e39,2'], shot(FRAMES.shotSync)),
  // --view= (empty) leaves the default
  paired('shot-view-empty', ['ss', '--view='], shot(FRAMES.shotSync)),
  { id: 'shot-bad-view', argv: ['ss', '--view=editor'] },
  paired('shot-bad-view-json', ['--json', 'ss', '--view= Scene'], shot(FRAMES.shotSync)),
  { id: 'shot-bad-grid-zero', argv: ['ss', '--grid=0'] },
  { id: 'shot-bad-grid-text', argv: ['ss', '--grid=wide'] },
  { id: 'shot-bad-at', argv: ['ss', '--at=960'] },
  { id: 'shot-bad-id', argv: ['ss', '--id=x'] },
  { id: 'shot-unknown-option', argv: ['ss', '--outpu=x.png'] },

  // ── profile_analyze ──
  paired('profile', ['profile_analyze'], profile(FRAMES.profile)),
  paired('profile-json', ['--json', 'profile_analyze'], profile(FRAMES.profile)),
  paired('profile-alias', ['profile', '--frames=60', '--top=2'], profile(FRAMES.profileThin)),
  paired('profile-dump', ['profile_analyze', '--dump'], profile(FRAMES.profileThin)),
  paired('profile-dump-path', ['profile_analyze', '--dump=Reports/slow.txt'], profile(FRAMES.profileThin)),
  // The switch is normalized like any other: =false is the text "false", a path of that name
  paired('profile-dump-false', ['profile_analyze', '--dump=false'], profile(FRAMES.profileThin)),
  paired('profile-failed', ['profile_analyze'], profile(FRAMES.profileFailed)),
  paired('profile-failed-json', ['--json', 'profile_analyze'], profile(FRAMES.profileFailed)),
  paired('profile-failed-bare', ['profile_analyze'], profile(FRAMES.profileFailedBare)),
  paired('profile-result-not-object', ['profile_analyze'], profile(FRAMES.resultNotObject)),
  paired('profile-garbage', ['profile_analyze'], answering({ profile_analyze: 'garbage' })),
  { id: 'profile-bad-frames', argv: ['profile_analyze', '--frames=abc'] },
  { id: 'profile-bad-top-json', argv: ['--json', 'profile_analyze', '--top', '2.5'] },
  { id: 'profile-unknown-option', argv: ['profile_analyze', '--frame=60'] },

  // ── the documentation ──
  // (A chapter's text is not a golden: it is the repository's own Docs/Embedded, and
  // what is checked is that an engine prints the file as it is — tests/docSections.ts.
  // Here is everything that is not a chapter's text.)
  // The section name is a catalog key: trimmed, but a space after the tool's slash is part of the key
  { id: 'docs-script-ref-leading-space', argv: ['script_ref', ' Safety'] },
  { id: 'docs-script-ref-unknown', argv: ['script_ref', 'nope'] },
  { id: 'docs-script-ref-unknown-json', argv: ['--json', 'script_ref', 'nope'] },
  // … and the file name is not one either
  { id: 'docs-script-ref-dot-md', argv: ['script_ref', 'safety.md'] },
  // A name that walks out of the catalog is an unknown section, everywhere — the
  // C# disk fallback serves only the nine catalog keys now (it used to follow the
  // ".." when a Docs/Embedded sat where it looks)
  { id: 'docs-script-ref-outside', argv: ['script_ref', '../workflow/overview'] },
  { id: 'docs-script-ref-outside-json', argv: ['--json', 'script_ref', '../workflow/overview'] },
  { id: 'docs-script-ref-outside-backslashes', argv: ['script_ref', '..\\workflow\\overview'] },
  { id: 'docs-script-ref-too-many', argv: ['script_ref', 'a', 'b'] },
  { id: 'docs-usl-ref-unknown', argv: ['usl_ref', 'verbs'] },
  { id: 'docs-usl-ref-unknown-json', argv: ['--json', 'usl_ref', 'Verbs'] },

  ...HELP_PER_COMMAND,
]
