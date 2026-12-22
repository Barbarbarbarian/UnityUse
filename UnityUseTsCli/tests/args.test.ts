/** Flag parsing: the vectors of tools/CliArgumentTests/Program.cs (the C# engine's
 * own lock on ParseFlags) plus the exact error texts the C# engine prints. */

import assert from 'node:assert/strict'
import { test } from 'node:test'
import {
  getBoolFlag,
  getFlag,
  levenshtein,
  parseBoolFlag,
  parseFlags,
  parseIntFlag,
  tryParseBoolean,
  tryParseInt32,
} from '../src/args.ts'
import type { FlagSpec } from '../src/args.ts'
import { CLOSED_STDIN } from '../src/context.ts'
import type { RunContext } from '../src/context.ts'

/** A context whose stderr sink keeps the message writeError reports, without the
 * text-mode "Error: " prefix (golden.test.ts covers the full line). */
function makeContext(jsonMode = false): { ctx: RunContext; errors: string[] } {
  const errors: string[] = []
  const ctx: RunContext = {
    jsonMode,
    cwd: process.cwd(),
    env: process.env,
    log: { fileLog: () => {}, trace: () => {} },
    stdin: CLOSED_STDIN,
    exitCode: 0,
    out: () => {},
    write: () => {},
    err: (line) => {
      errors.push(line.replace(/^Error: /, ''))
    },
  }
  return { ctx, errors }
}

/** The spec of the C# argument tests. */
const SPEC: FlagSpec = {
  known: ['--grid', '--view', '--output', '--real'],
  bool: ['--real'],
  optionalNumeric: ['--grid'],
  ignoreCase: true,
}

function parse(args: readonly string[], spec: FlagSpec = SPEC) {
  const { ctx, errors } = makeContext()
  const parsed = parseFlags(ctx, args, spec)
  return { parsed, errors, exitCode: ctx.exitCode }
}

test('--grid: optional numeric flag (CliArgumentTests vectors)', () => {
  assert.deepEqual(parse(['--grid']).parsed?.flags.get('--grid'), '')
  assert.deepEqual(parse(['--grid']).parsed?.positionals, [])

  assert.equal(parse(['--grid=100']).parsed?.flags.get('--grid'), '100')
  assert.equal(parse(['--grid', '100']).parsed?.flags.get('--grid'), '100')

  const bare = parse(['--grid', 'MainCamera'])
  assert.equal(bare.parsed?.flags.get('--grid'), '', 'a bare --grid records the optional-value marker')
  assert.deepEqual(bare.parsed?.positionals, ['MainCamera'], 'and does not eat the positional target')

  const beforeFlag = parse(['--grid', '--view=game'])
  assert.equal(beforeFlag.parsed?.flags.get('--grid'), '')
  assert.equal(beforeFlag.parsed?.flags.get('--view'), 'game')

  assert.equal(parse(['--grid=-1']).parsed?.flags.get('--grid'), '-1', 'a negative value reaches command validation')
  assert.equal(parse(['--grid=abc']).parsed?.flags.get('--grid'), 'abc', 'a non-numeric value reaches command validation')

  assert.equal(parse(['--real']).parsed?.flags.get('--real'), 'true')
  assert.deepEqual(parse(['--real']).parsed?.positionals, [])
})

test('a value option with no value is an error that stops the command', () => {
  const { parsed, errors, exitCode } = parse(['--output'])
  assert.equal(parsed, undefined)
  assert.deepEqual(errors, ['Option --output requires a value'])
  assert.equal(exitCode, 2)
})

test('option names are case-insensitive where the command says so, and values follow', () => {
  const { parsed } = parse(['--GRID=4', '--Real=False', '--VIEW', 'game'])
  assert.equal(parsed?.flags.get('--grid'), '4')
  assert.equal(parsed?.flags.get('--real'), 'false')
  assert.equal(parsed?.flags.get('--view'), 'game')
  assert.equal(getFlag(parsed!, '-x', '--view'), 'game')
})

test('a command built with the default comparer matches option names case-sensitively', () => {
  const spec: FlagSpec = { known: ['--action'], ignoreCase: false }
  const { parsed, errors, exitCode } = parse(['--ACTION=x'], spec)
  assert.equal(parsed, undefined)
  assert.equal(exitCode, 2)
  assert.deepEqual(errors, ['Unknown option: --ACTION. Did you mean --action?'])
  assert.equal(parse(['--action=x'], spec).parsed?.flags.get('--action'), 'x')
})

test('unknown options: a near match within distance 3 is suggested, in declaration order', () => {
  const find: FlagSpec = {
    known: ['-r', '--regex', '--use_regex', '-t', '--type', '-p', '--path', '--id', '--instance_id', '--include-inactive', '--max-results', '--max_results'],
    bool: ['-r', '--regex', '--use_regex'],
    ignoreCase: true,
  }
  assert.deepEqual(parse(['--depth', '3'], find).errors, ['Unknown option: --depth. Did you mean --path?'])
  assert.deepEqual(parse(['--dept', '3'], find).errors, ['Unknown option: --dept. Did you mean --type?'])
  assert.deepEqual(parse(['--zzzzzzzz'], find).errors, ['Unknown option: --zzzzzzzz'])
})

test('single-dash options take the same =value split as the double-dash spelling', () => {
  const find: FlagSpec = {
    known: ['-r', '-t', '--type'],
    bool: ['-r'],
    ignoreCase: true,
  }
  assert.equal(parse(['-t=Button'], find).parsed?.flags.get('-t'), 'Button')
  assert.equal(parse(['-t', 'Button'], find).parsed?.flags.get('-t'), 'Button')
  assert.equal(parse(['--type=Button'], find).parsed?.flags.get('--type'), 'Button')
  // a switch with an attached value
  assert.equal(parse(['-r=true'], find).parsed?.flags.get('-r'), 'true')
  assert.equal(parse(['-r'], find).parsed?.flags.get('-r'), 'true')
  // the name alone is reported when unknown — not the whole token
  const unknown = parse(['-q=1'], find)
  assert.equal(unknown.parsed, undefined)
  assert.deepEqual(unknown.errors, ['Unknown option: -q. Did you mean -r?'])
  // a bare negative number stays a positional, a bare "-" too
  assert.deepEqual(parse(['-5'], find).parsed?.positionals, ['-5'])
  assert.deepEqual(parse(['-'], find).parsed?.positionals, ['-'])
})

test('bool switches accept =true/false/1/0 in any case; anything else is an error', () => {
  for (const [raw, expected] of [['=true', 'true'], ['=TRUE', 'true'], ['=1', 'true'], ['=false', 'false'], ['=0', 'false']] as const) {
    assert.equal(parse([`--real${raw}`]).parsed?.flags.get('--real'), expected, raw)
  }
  for (const raw of ['=yes', '=2', '=', '=no']) {
    const { parsed, errors, exitCode } = parse([`--real${raw}`])
    assert.equal(parsed, undefined, raw)
    assert.equal(exitCode, 2)
    assert.deepEqual(errors, [`Invalid value for --real: '${raw.slice(1)}' (expected true or false; 1 or 0 also accepted)`])
  }
})

test('negative numbers are positionals, and pass as values of a value option', () => {
  const get: FlagSpec = { known: ['--id'], ignoreCase: true }
  assert.deepEqual(parse(['-14568'], get).parsed?.positionals, ['-14568'])
  assert.equal(parse(['--id', '-14568'], get).parsed?.flags.get('--id'), '-14568')
  assert.equal(parse(['--id=-14568'], get).parsed?.flags.get('--id'), '-14568')
  assert.deepEqual(parse(['-'], get).parsed?.positionals, ['-'])
  assert.deepEqual(parse(['+7'], get).parsed?.positionals, ['+7'])
})

test('getBoolFlag: absent → false; an unparsable value is reported and reads as false', () => {
  const ok = makeContext()
  assert.equal(getBoolFlag(ok.ctx, parse(['--real']).parsed!, '--real'), true)
  assert.equal(getBoolFlag(ok.ctx, parse(['--real=0']).parsed!, '--real', '--x'), false)
  assert.equal(getBoolFlag(ok.ctx, parse([]).parsed!, '--real'), false)

  const bad = makeContext()
  const parsed = parseFlags(bad.ctx, [], SPEC)!
  ;(parsed.flags as Map<string, string>).set('--real', 'yes') // unreachable through parseFlags; guards the reader
  assert.equal(getBoolFlag(bad.ctx, parsed, '--real'), false)
  assert.equal(bad.ctx.exitCode, 2)
  assert.deepEqual(bad.errors, ["Invalid value for --real: 'yes' (expected true or false; 1 or 0 also accepted)"])
})

test('strict value parsers report the exact C# texts', () => {
  const ctx = makeContext().ctx
  assert.deepEqual(parseIntFlag(ctx, undefined, '--depth', 1), { ok: true, value: 1 })
  assert.deepEqual(parseIntFlag(ctx, '3', '--depth', 1), { ok: true, value: 3 })
  assert.deepEqual(parseIntFlag(ctx, 'x', '--depth', 1), { ok: false })
  assert.equal(ctx.exitCode, 2)
  assert.deepEqual(makeContext().errors, [])
  assert.equal(makeContext(true).ctx.jsonMode, true)

  const badInt = makeContext()
  parseIntFlag(badInt.ctx, '1.5', '--id', 0)
  assert.deepEqual(badInt.errors, ["Invalid value for --id: '1.5' (expected an integer)"])

  const badBool = makeContext()
  parseBoolFlag(badBool.ctx, '1', '--include-inactive', true)
  assert.deepEqual(badBool.errors, ["Invalid value for --include-inactive: '1' (expected true or false)"])
})

test('int.TryParse and bool.TryParse semantics', () => {
  for (const [text, expected] of [
    ['+7', 7], [' 12 ', 12], ['007', 7], ['-0', 0], ['2147483647', 2147483647], ['-2147483648', -2147483648],
    ['1,000', undefined], ['0x10', undefined], ['1.0', undefined], ['2147483648', undefined], ['١٢٣', undefined],
    ['1_000', undefined], ['--5', undefined], ['', undefined],
  ] as const) {
    assert.equal(tryParseInt32(text), expected, JSON.stringify(text))
  }
  for (const [text, expected] of [['True', true], [' true ', true], ['false', false], ['FALSE', false], ['1', undefined], ['yes', undefined], ['', undefined]] as const) {
    assert.equal(tryParseBoolean(text), expected, JSON.stringify(text))
  }
})

test('Levenshtein vectors, shared with the Unity package\'s FuzzyHint tests (case-insensitive)', () => {
  assert.equal(levenshtein('kitten', 'sitting'), 3)
  assert.equal(levenshtein('repeat', 'repete'), 2)
  assert.equal(levenshtein('Repeat', 'repete'), 2)
  assert.equal(levenshtein('get_logs', 'get_log'), 1)
  assert.equal(levenshtein('objct', 'object'), 1)
  assert.equal(levenshtein('', 'abc'), 3)
})
