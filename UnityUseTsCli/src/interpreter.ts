/** The command interpreter, ported from CliFramework/CommandInterpreter +
 * ConsoleShell: one registry (case-insensitive, aliases are second keys), the five
 * local commands, `help`, the batch runner and the catch-all that turns an escaped
 * exception into a reported failure instead of a stack trace on stdout.
 */

import { readFileSync, statSync } from 'node:fs'
import { resolve } from 'node:path'
import { ExitNow, writeError } from './context.ts'
import type { RunContext } from './context.ts'
import { exitCodeHelpTable } from './exitCodes.ts'
import { stringifyJson } from './jsonText.ts'
import { commandMeta, EXIT_CODE_TABLE } from './table.ts'
import { printVersion } from './version.ts'

export interface Command {
  readonly name: string
  readonly alias: string | null
  readonly description: string
  readonly usage: string
  /** Long description `help <command>` prints under "Details:", or null when there is none. */
  readonly detail: string | null
  /** Arity check before execute; false → "Invalid arguments. Usage: …", exit 2. */
  readonly validate: (params: readonly string[]) => boolean
  readonly execute: (params: readonly string[], ctx: RunContext) => Promise<void> | void
}

/** `help` and `--help`: the --json output contract, kept in step with the response pipeline. */
const GLOBAL_OPTIONS_HELP = `Global option --json (or --format=json, or env UNITYUSE_JSON=1), usable with ANY command:
  stdout is always a single JSON document. Success -> {"id","success":true,"result",...}, exit 0.
  Any failure (Unity handler error, business error, connection, protocol limit) ->
  {"id","success":false,"error":{"message","type","exit_code","retryable"},"_reminder"}. The
  process exit code = f(error.type) (see Exit codes) — nonzero on failure. type is one of
  unity|connection|cli|protocol|timeout. Local failures (connection/usage) print the envelope
  on stderr and leave stdout empty. get_object --json additionally maps componentDetails[].
  properties to the structured [{key,value,display}] array and renames children_summary to children.

Client-side file logging (off by default; same env vars for CLI, MCP Server and dsh-plugin):
  UNITYUSE_LOG_FILE=1|<path>  append Info/Error log to $TMPDIR/unity-use-cli.log (or <path>).
  UNITYUSE_DEBUG=1            add DEBUG-level traces to the log FILE (connection setup, wire traffic, await_log per-poll timings). stderr carries only real errors; tail -f the log file for a live stream. Files
  over 5 MB rotate to .old at startup. Names never match the unity_use_* pipe glob.`

export class CommandInterpreter {
  /** Lower-cased name or alias → command. Insertion order is the `help` listing order. */
  private readonly byKey = new Map<string, Command>()

  constructor() {
    const local = (name: string, validate: Command['validate'], execute: Command['execute']): void => {
      this.addCommand({ ...commandMeta(name), detail: null, validate, execute })
    }
    local('help', (p) => p.length <= 1, (p, ctx) => { this.help(p, ctx) })
    local('run', (p) => p.length === 1, (p, ctx) => this.runBatchFile(p[0]!, ctx))
    local('cwd', (p) => p.length === 0, (_p, ctx) => { ctx.out(ctx.cwd) })
    local('print', (p) => p.length > 0, (p, ctx) => { ctx.out(p.join(' ')) })
    local('version', (p) => p.length === 0, (_p, ctx) => { printVersion(ctx) })
  }

  /** Registers a command under its name and, when it has one, its alias. A second
   * command or alias claiming an existing key is a programming error. */
  addCommand(command: Command): void {
    const register = (key: string): void => {
      const mapKey = key.toLowerCase()
      if (this.byKey.has(mapKey)) throw new Error(`command or alias '${key}' is already registered`)
      this.byKey.set(mapKey, command)
    }
    register(command.name)
    if (command.alias !== null && command.alias !== '') register(command.alias)
  }

  /** The distinct commands in registration order (an alias shares its command's entry). */
  commands(): Command[] {
    return [...new Set(this.byKey.values())]
  }

  /** Whether `name` (or an alias) is registered; case-insensitive like every lookup. */
  has(name: string): boolean {
    return this.byKey.has(name.toLowerCase())
  }

  /** One line of a batch file / interactive input, tokenized here. */
  async execute(input: string, ctx: RunContext): Promise<boolean> {
    return this.executeParsed(splitArguments(input), ctx)
  }

  /** Already-tokenized arguments, starting with the command name (the process entry). */
  async executeParsed(parts: readonly string[], ctx: RunContext): Promise<boolean> {
    try {
      if (parts.length === 0) return true
      const commandName = parts[0]!
      const parameters = parts.slice(1)

      if (commandName === '--help' || commandName === '-h') {
        this.help([], ctx)
        return true
      }
      if (commandName === '--version' || commandName === '-v') {
        printVersion(ctx)
        return true
      }

      // Subcommand help: only as the LAST token ("get_object --help"), and only for a known command.
      const last = parameters[parameters.length - 1]
      if ((last === '--help' || last === '-h') && this.byKey.has(commandName.toLowerCase())) {
        this.help([commandName], ctx)
        return true
      }

      const command = this.byKey.get(commandName.toLowerCase())
      if (command === undefined) {
        writeError(ctx, `Command not found: '${commandName}'. Type 'help' for available commands.`, 'cli')
        return true
      }
      if (!command.validate(parameters)) {
        writeError(ctx, `Invalid arguments. Usage: ${command.usage}`, 'cli')
        return true
      }
      await command.execute(parameters, ctx)
      return true
    } catch (error) {
      // Environment.Exit from inside a command ends the run; it is not a reported failure.
      if (error instanceof ExitNow) throw error
      // An exception that escaped a command is a bug in the command, not a usage problem.
      writeError(ctx, `unexpected CLI error (internal): ${describe(error)}`, 'cli')
      return false
    }
  }

  private help(parameters: readonly string[], ctx: RunContext): void {
    if (parameters.length === 0) {
      if (ctx.jsonMode) {
        // stdout is one JSON document a script can read: the command list plus the exit-code table
        ctx.out(
          stringifyJson({
            commands: this.commands().map((c) => ({
              name: c.name,
              alias: c.alias,
              description: c.description,
              usage: c.usage,
            })),
            exit_codes: EXIT_CODE_TABLE.map((row) => ({
              code: row.code,
              name: row.name,
              type: row.type,
              retry: row.retry,
              meaning: row.meaning,
            })),
          }),
        )
        return
      }
      ctx.out('Available commands:')
      for (const command of this.commands()) {
        const aliasText = command.alias !== null ? ` (${command.alias})` : ''
        ctx.out(`  ${command.name.padEnd(10)}${aliasText.padEnd(10)} ${command.description}`)
      }
      ctx.out('')
      ctx.out(`Type 'help <command>' for details`)
      ctx.out('')
      ctx.out(GLOBAL_OPTIONS_HELP)
      ctx.out('')
      ctx.out(exitCodeHelpTable())
      return
    }

    const command = this.byKey.get(parameters[0]!.toLowerCase())
    if (command === undefined) {
      ctx.out(`No help available for '${parameters[0]}'`)
      return
    }
    ctx.out(`Command: ${command.name}`)
    if (command.alias !== null) ctx.out(`Alias: ${command.alias}`)
    ctx.out(`Description: ${command.description}`)
    ctx.out(`Usage: ${command.usage}`)
    if (command.detail !== null) ctx.out(`Details:\n ${command.detail}`)
  }

  /** `run <file>`: one command per line; blank lines and `//` comments are skipped.
   * A command that merely FAILS does not stop the batch (its exit code stays set);
   * only an interpreter-level exception does. */
  private async runBatchFile(filePath: string, ctx: RunContext): Promise<void> {
    // A relative path is relative to the run's working directory (which is not
    // necessarily this process's, when run() is driven in-process).
    const path = resolve(ctx.cwd, filePath)
    // File.Exists: false for a directory too
    if (!isRegularFile(path)) {
      writeError(ctx, `run: file not found: ${filePath}`, 'cli')
      return
    }
    try {
      const text = readFileSync(path, 'utf-8')
      const lines = text.split(/\r\n|\n|\r/)
      // File.ReadLines yields no final empty line for a trailing newline
      if (lines[lines.length - 1] === '') lines.pop()
      for (const [index, line] of lines.entries()) {
        const trimmed = line.trim()
        if (trimmed === '' || trimmed.startsWith('//')) continue
        if (!(await this.execute(trimmed, ctx))) {
          ctx.out(`[Line ${index + 1}] Execution stopped`)
          break
        }
      }
    } catch (error) {
      ctx.out(`File error: ${error instanceof Error ? error.message : String(error)}`)
    }
  }
}

function isRegularFile(path: string): boolean {
  try {
    return statSync(path).isFile()
  } catch {
    return false
  }
}

/** CommandLineParser.SplitArguments: a token is either "double quoted", 'single quoted'
 * or a run of non-blank characters (quotes in the middle of a token are literal). */
const TOKEN = /"([^"]*)"|'([^']*)'|(\S+)/g

export function splitArguments(commandLine: string): string[] {
  const args: string[] = []
  for (const match of commandLine.matchAll(TOKEN)) {
    const arg = match[1] ?? match[2] ?? match[3]
    if (arg !== undefined) args.push(arg)
  }
  return args
}

function describe(error: unknown): string {
  if (error instanceof Error) return `${error.message}\n${error.stack ?? ''}`
  return String(error)
}
