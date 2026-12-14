/** One process run: strip the global --json, assemble the interpreter with every
 * command of the frozen surface, dispatch, and return the exit code. Everything
 * here is process-independent — `main.ts` owns argv, the real streams and signals.
 */

import { createFileLog } from '../../UnityUseTsCore/src/node/log.ts'
import type { FileLog } from '../../UnityUseTsCore/src/node/log.ts'
import commandDetails from './command-details.json' with { type: 'json' }
import { UNITY_COMMANDS } from './commands/index.ts'
import type { UnityCommand } from './commands/index.ts'
import { ExitNow, writeError } from './context.ts'
import type { RunContext, StdinSource } from './context.ts'
import type { CliIo } from './io.ts'
import { CommandInterpreter } from './interpreter.ts'
import type { Command } from './interpreter.ts'
import { COMMAND_TABLE, PRODUCT_NAME } from './table.ts'

/** `help <command>` long text per command, extracted from the C# engine
 * (tests/record-golden.ts); absent for the commands that have none. */
const COMMAND_DETAILS: Readonly<Record<string, string>> = commandDetails

export interface RunOptions {
  /** Environment to read `UNITYUSE_JSON` from; default `process.env`. */
  readonly env?: Readonly<Record<string, string | undefined>>
  /** Working directory the commands see; default `process.cwd()`. */
  readonly cwd?: string
  /** Client-side file log; default the real one (`unity-use-cli`). */
  readonly log?: FileLog
  /** What `execute_stdin` reads; default the process's stdin. */
  readonly stdin?: StdinSource
}

/** The process's stdin: a terminal is not read (nothing would ever end it). */
function processStdin(): StdinSource {
  return {
    redirected: process.stdin.isTTY !== true,
    readAll: () =>
      new Promise((resolve, reject) => {
        let text = ''
        process.stdin.setEncoding('utf8')
        process.stdin.on('data', (chunk: string) => {
          text += chunk
        })
        process.stdin.on('end', () => resolve(text))
        process.stdin.on('error', reject)
      }),
  }
}

export async function run(argv: readonly string[], io: CliIo, options: RunOptions = {}): Promise<number> {
  const env = options.env ?? process.env

  // Global --json / --format=json / UNITYUSE_JSON=1 is taken out before any command
  // parses. Exact token match only — an option VALUE such as --args '{"json":1}' is left alone.
  let jsonMode = env['UNITYUSE_JSON'] === '1'
  const remaining: string[] = []
  for (const arg of argv) {
    if (arg === '--json' || arg === '--format=json' || arg === '--format:json') jsonMode = true
    else remaining.push(arg)
  }

  const ctx: RunContext = {
    jsonMode,
    cwd: options.cwd ?? process.cwd(),
    env,
    log: options.log ?? createFileLog('unity-use-cli'),
    stdin: options.stdin ?? processStdin(),
    exitCode: 0,
    out: (line, style) => io.out(line, style),
    write: (text) => io.write(text),
    err: (line, style) => io.err(line, style),
  }

  // No arguments: usage, exit 0. Never an interactive prompt — the caller is an agent's child process.
  if (remaining.length === 0) {
    ctx.out(`Usage: ${PRODUCT_NAME} <command> [options] [--json]`)
    ctx.out(`Type '${PRODUCT_NAME} help' for available commands and the --json output contract.`)
    return 0
  }

  try {
    await createInterpreter().executeParsed(remaining, ctx)
  } catch (error) {
    // Environment.Exit from inside a command: the run ends here with the code set so far.
    if (error instanceof ExitNow) return error.code
    throw error
  }
  return ctx.exitCode
}

/** The interpreter with the full frozen surface: the five local commands from its
 * constructor, then every Unity-facing command in table order. The long help text
 * comes from src/command-details.json for every command alike.
 *
 * `implementations` is the registry to draw from — the real one, unless a test
 * wants to see what a missing entry does. */
export function createInterpreter(implementations: Readonly<Record<string, UnityCommand>> = UNITY_COMMANDS): CommandInterpreter {
  const interpreter = new CommandInterpreter()
  for (const meta of COMMAND_TABLE) {
    if (interpreter.has(meta.name)) continue
    const detail = COMMAND_DETAILS[meta.name] ?? null
    const implementation = implementations[meta.name]
    interpreter.addCommand(
      implementation === undefined
        ? { ...meta, detail, validate: () => true, execute: notYetPorted(meta.name) }
        : { ...meta, detail, ...implementation },
    )
  }
  return interpreter
}

/** Stand-in for a command of the frozen surface without an implementation: listed
 * by `help` like the C# engine lists it, refused clearly when invoked. The surface
 * is complete today (tests/cli.test.ts locks it) — this is what a re-shot baseline
 * meets until its new command is ported, never a silent "success". */
function notYetPorted(name: string): Command['execute'] {
  return (_params, ctx) => {
    writeError(ctx, `'${name}' is not available in this build of the TypeScript CLI yet`, 'cli')
  }
}
