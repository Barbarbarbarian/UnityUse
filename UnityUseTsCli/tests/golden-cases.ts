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

import type { FakeInstance } from './fake-unity.ts'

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

  ...HELP_PER_COMMAND,
]
