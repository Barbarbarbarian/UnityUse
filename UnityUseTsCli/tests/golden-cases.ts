/** The parity matrix. Every case is run through the C# engine once
 * (tests/record-golden.ts writes tests/golden/<id>.json) and through this engine
 * on every test run (tests/golden.test.ts): stdout, stderr and the exit code
 * must match after normalizeGolden().
 *
 * Add a case whenever you port or fix a command — the recorder captures what
 * UnityUse.exe actually does, quirks included; this engine's job is to match it.
 */

export interface GoldenCase {
  /** Id, also the file stem under tests/golden/. */
  readonly id: string
  /** Arguments after the program name. */
  readonly argv: readonly string[]
  /** Extra environment for the run. UNITYUSE_JSON / UNITYUSE_LOG_FILE / UNITYUSE_DEBUG
   * are scrubbed first, so a case only sees them when it sets them here. */
  readonly env?: Readonly<Record<string, string>>
  /** Files created in the run directory before the command starts. */
  readonly files?: Readonly<Record<string, string>>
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

  ...HELP_PER_COMMAND,
]
