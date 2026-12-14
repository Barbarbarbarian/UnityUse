/** The Unity-facing commands, each keyed by its primary name in the frozen table.
 *
 * An entry supplies only what the table and the help-text extract do not: the arity
 * check and the behavior. Everything a consumer READS about a command — name, alias,
 * description, usage (tools/cli-help-baseline.json) and the long `help` text
 * (src/command-details.json) — comes from the C# engine, so `help` cannot drift.
 */

import type { Command } from '../interpreter.ts'
import { awaitLogCommand } from './await_log.ts'
import { captureScreenshotCommand } from './capture_screenshot.ts'
import { clickUiCommand } from './click_ui.ts'
import { scriptRefCommand, uslRefCommand, workflowCommand } from './docs.ts'
import { executeCodeCommand } from './execute_code.ts'
import { executeScriptCommand } from './execute_script.ts'
import { executeStdinCommand } from './execute_stdin.ts'
import { fillInputFieldCommand } from './fill_input_field.ts'
import { findObjectsCommand } from './find_objects.ts'
import { findReferencesCommand } from './find_references.ts'
import { getObjectCommand } from './get_object.ts'
import { getLogsCommand } from './get_logs.ts'
import { listAddonsCommand } from './list_addons.ts'
import { listHierarchyCommand } from './list_hierarchy.ts'
import { pairCommand } from './pair.ts'
import { playModeCommand } from './play_mode.ts'
import { profileAnalyzeCommand } from './profile_analyze.ts'
import { refreshAssetsCommand } from './refresh_assets.ts'
import { runTestsCommand } from './run_tests.ts'
import { uslCommand } from './run_usl.ts'
import { scanCommand } from './scan.ts'
import { scanTestsCommand } from './scan_tests.ts'
import { statusCommand } from './status.ts'

/** What an implementation adds to its table row. */
export type UnityCommand = Pick<Command, 'validate' | 'execute'>

export const UNITY_COMMANDS: Readonly<Record<string, UnityCommand>> = {
  scan: scanCommand,
  pair: pairCommand,
  list_hierarchy: listHierarchyCommand,
  get_object: getObjectCommand,
  status: statusCommand,
  list_addons: listAddonsCommand,
  refresh_assets: refreshAssetsCommand,
  play_mode: playModeCommand,
  find_objects: findObjectsCommand,
  find_references: findReferencesCommand,
  execute_script: executeScriptCommand,
  execute_code: executeCodeCommand,
  execute_stdin: executeStdinCommand,
  get_logs: getLogsCommand,
  await_log: awaitLogCommand,
  scan_tests: scanTestsCommand,
  run_tests: runTestsCommand,
  click_ui: clickUiCommand,
  fill_input_field: fillInputFieldCommand,
  run_usl: uslCommand,
  capture_screenshot: captureScreenshotCommand,
  profile_analyze: profileAnalyzeCommand,
  workflow: workflowCommand,
  script_ref: scriptRefCommand,
  usl_ref: uslRefCommand,
}
