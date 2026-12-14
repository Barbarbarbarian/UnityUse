/** In-process behavior of the interpreter: the frozen surface, the --json contract,
 * exit codes. (Output parity with the C# engine is golden.test.ts.) */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { EXIT_CODES, RETRYABLE_TYPES } from '../../UnityUseTsCore/src/core/envelope.ts'
import type { ErrorType } from '../../UnityUseTsCore/src/core/envelope.ts'
import { isRetryable, mapExitCode } from '../src/exitCodes.ts'
import { CommandInterpreter, splitArguments } from '../src/interpreter.ts'
import { CLOSED_STDIN } from '../src/context.ts'
import type { RunContext } from '../src/context.ts'
import type { CliIo } from '../src/io.ts'
import { UNITY_COMMANDS } from '../src/commands/index.ts'
import { createInterpreter, run } from '../src/run.ts'
import { COMMAND_TABLE, EXIT_CODE_TABLE } from '../src/table.ts'
import { makeHarness } from './helpers.ts'

interface Outcome {
  readonly code: number
  readonly stdout: string
  readonly stderr: string
}

async function cli(argv: readonly string[], env: Record<string, string> = {}, cwd?: string): Promise<Outcome> {
  let stdout = ''
  let stderr = ''
  const io: CliIo = {
    out: (line) => {
      stdout += `${line}\n`
    },
    write: (text) => {
      stdout += text
    },
    err: (line) => {
      stderr += `${line}\n`
    },
  }
  const base: Record<string, string | undefined> = { ...process.env }
  delete base['UNITYUSE_JSON']
  const code = await run(argv, io, {
    ...(cwd === undefined ? {} : { cwd }),
    env: { ...base, ...env },
    log: { fileLog: () => {}, trace: () => {} },
  })
  return { code, stdout, stderr }
}

test('help --json is the frozen manifest: commands and exit codes equal tools/cli-help-baseline.json', async () => {
  const { code, stdout } = await cli(['help', '--json'])
  assert.equal(code, 0)
  assert.deepEqual(JSON.parse(stdout), { commands: COMMAND_TABLE, exit_codes: EXIT_CODE_TABLE })
})

test('every command of the frozen surface is registered, under its name and its alias', async () => {
  const { stdout } = await cli(['help'])
  for (const meta of COMMAND_TABLE) {
    assert.match(stdout, new RegExp(`^  ${meta.name}`, 'm'), `${meta.name} is listed`)
    const byName = await cli([meta.name, '--help'])
    assert.equal(byName.stdout.split('\n')[0], `Command: ${meta.name}`)
    if (meta.alias !== null) {
      const byAlias = await cli([meta.alias, '--help'])
      assert.equal(byAlias.stdout, byName.stdout, `${meta.alias} resolves to ${meta.name}`)
    }
  }
})

test('the exit-code table and the type → code mapping in the shared library tell the same story', () => {
  for (const type of Object.keys(EXIT_CODES) as ErrorType[]) {
    const rows = EXIT_CODE_TABLE.filter((row) => row.type === type)
    assert.equal(rows.length, 1, `exactly one table row carries type ${type}`)
    assert.equal(mapExitCode(type), rows[0]!.code)
    assert.equal(isRetryable(type), rows[0]!.retry)
    assert.equal(isRetryable(type), RETRYABLE_TYPES.has(type))
  }
  assert.equal(mapExitCode('something-new'), 1, 'an unknown type falls back to 1, never 0')
  assert.equal(isRetryable('something-new'), false)
})

test('--json failures: the envelope goes to stderr, stdout stays empty, the code is typed', async () => {
  const { code, stdout, stderr } = await cli(['nope'], { UNITYUSE_JSON: '1' })
  assert.equal(stdout, '')
  assert.equal(code, 2)
  assert.deepEqual(JSON.parse(stderr), {
    id: null,
    success: false,
    error: {
      message: "Command not found: 'nope'. Type 'help' for available commands.",
      type: 'cli',
      exit_code: 2,
      retryable: false,
    },
    _reminder: null,
  })
})

test('all three global --json spellings behave the same', async () => {
  const flag = (await cli(['--json', 'nope'])).stderr
  assert.equal((await cli(['--format=json', 'nope'])).stderr, flag)
  assert.equal((await cli(['--format:json', 'nope'])).stderr, flag)
  assert.equal((await cli(['nope'], { UNITYUSE_JSON: '1' })).stderr, flag)
})

test('--json is stripped as an exact token only — an option value that merely starts with it is data', async () => {
  const { stdout, stderr } = await cli(['print', '--json=true'])
  assert.equal(stdout, '--json=true\n')
  assert.equal(stderr, '')
})

test('the surface is complete: every Unity-facing command of the frozen table has an implementation, and nothing else is registered', () => {
  const local = ['help', 'run', 'cwd', 'print', 'version']
  const expected = COMMAND_TABLE.map((meta) => meta.name).filter((name) => !local.includes(name)).sort()
  // A command the C# engine gains is not ported until it is registered here; this is what a re-shot baseline meets
  assert.deepEqual(Object.keys(UNITY_COMMANDS).sort(), expected)
})

test('a command of the table without an implementation refuses with exit 2 instead of pretending', async () => {
  // None is missing today (the test above). The stand-in is for the day the baseline gains a command
  const interpreter = createInterpreter({})
  assert.ok(interpreter.has('scan'), 'listed and dispatchable like every other command')
  for (const json of [false, true]) {
    const h = await makeHarness({ json })
    try {
      await interpreter.executeParsed(['scan'], h.ctx)
      assert.equal(h.ctx.exitCode, 2)
      assert.equal(h.stdout(), '', `stdout stays empty (json: ${json})`)
      if (json) {
        assert.deepEqual(JSON.parse(h.stderr()), {
          id: null,
          success: false,
          error: { message: "'scan' is not available in this build of the TypeScript CLI yet", type: 'cli', exit_code: 2, retryable: false },
          _reminder: null,
        })
      } else {
        assert.equal(h.stderr(), "Error: 'scan' is not available in this build of the TypeScript CLI yet\n")
      }
    } finally {
      h.close()
    }
  }
})

test('no arguments: usage on stdout, exit 0, nothing on stderr', async () => {
  const { code, stdout, stderr } = await cli([])
  assert.equal(code, 0)
  assert.equal(stderr, '')
  assert.deepEqual(stdout.split('\n'), [
    'Usage: UnityUse <command> [options] [--json]',
    "Type 'UnityUse help' for available commands and the --json output contract.",
    '',
  ])
})

test('version reports the package version, a .ts build identity and protocol 1', async () => {
  const text = await cli(['version'])
  assert.equal(text.code, 0)
  assert.equal(text.stdout.split('\n')[1], 'The version of the UnityUse package inside the connected project is reported by: status (editor.package_version)')
  assert.match(text.stdout.split('\n')[0]!, /^UnityUse \S+ \(build \S+\.ts\) — protocol 1$/)
  const json = await cli(['--json', 'version'])
  const doc = JSON.parse(json.stdout) as { cli_version: string; build: string; protocol_version: number }
  assert.equal(doc.protocol_version, 1)
  assert.ok(doc.build.startsWith(`${doc.cli_version}+`), 'the build identity starts with the version')
})

test('an exception escaping a command is reported as a CLI failure, never dumped on stdout', async () => {
  const interpreter = new CommandInterpreter()
  interpreter.addCommand({
    name: 'explode',
    alias: null,
    description: 'a command with a bug',
    usage: 'explode',
    detail: null,
    validate: () => true,
    execute: () => {
      throw new Error('boom')
    },
  })
  const errors: string[] = []
  const out: string[] = []
  const ctx: RunContext = {
    jsonMode: false,
    cwd: process.cwd(),
    env: process.env,
    log: { fileLog: () => {}, trace: () => {} },
    stdin: CLOSED_STDIN,
    exitCode: 0,
    out: (line) => {
      out.push(line)
    },
    write: () => {},
    err: (line) => {
      errors.push(line)
    },
  }
  assert.equal(await interpreter.executeParsed(['explode'], ctx), false)
  assert.equal(ctx.exitCode, 2)
  assert.deepEqual(out, [])
  assert.equal(errors.length, 1)
  assert.match(errors[0]!, /^Error: unexpected CLI error \(internal\): boom\n/)
})

test('splitArguments: quotes delimit tokens only at their start; inner quotes are literal', () => {
  assert.deepEqual(splitArguments('print "hello world"'), ['print', 'hello world'])
  assert.deepEqual(splitArguments("print 'a b'"), ['print', 'a b'])
  assert.deepEqual(splitArguments('print a"b c"d'), ['print', 'a"b', 'c"d'])
  assert.deepEqual(splitArguments('print "unterminated'), ['print', '"unterminated'])
  assert.deepEqual(splitArguments('  print   x  '), ['print', 'x'])
  assert.deepEqual(splitArguments(''), [])
})
