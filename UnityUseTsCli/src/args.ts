/** Command-line flag parsing, ported from UnityCommandBase.ParseFlags.
 *
 * The rules, each of them load-bearing for an agent that guesses syntax:
 *
 *   --opt=v | --opt v            value option
 *   --switch | --switch=v        bool switch — v may be true/false/1/0 (case-insensitive);
 *                                anything else is an error, never a silent "true"
 *   --grid=v | --grid 100        optional numeric — `=v` is always recorded; the space
 *                                form only takes the next token when it is an integer,
 *                                so a positional target after a bare `--grid` survives
 *   -o v | -o=v                  single-dash options take the same =value split as the
 *                                double-dash spelling (the usage lines document
 *                                -t=<TypeName>; it used to be refused as "Unknown option")
 *   negative numbers             always positionals (`get_object -14568`)
 *   unknown option               error with a "Did you mean" for a known option within
 *                                Levenshtein distance 3 (case-insensitive)
 *
 * An error is reported through writeError and `undefined` is returned; the caller
 * returns right after — nothing runs with half-parsed arguments.
 */

import { writeError } from './context.ts'
import { dotnetTrim, trimNumberWhite } from './dotnetText.ts'
import type { RunContext } from './context.ts'

export interface FlagSpec {
  /** Options the command accepts, in declaration order (it decides which near match "Did you mean" picks). */
  readonly known: readonly string[]
  /** Switches: presence alone means "true"; `=true/false/1/0` is accepted too. */
  readonly bool?: readonly string[]
  /** Options that take an optional integer (`--grid`). */
  readonly optionalNumeric?: readonly string[]
  /** Whether option NAMES match case-insensitively. Value lookups always do.
   * Each command states what its C# original uses: most are case-insensitive, the
   * ones built with the default comparer are not. */
  readonly ignoreCase: boolean
}

export interface ParsedFlags {
  /** Option name (lower-cased when the spec folds case) → raw value. */
  readonly flags: ReadonlyMap<string, string>
  readonly positionals: readonly string[]
}

export function parseFlags(ctx: RunContext, args: readonly string[], spec: FlagSpec): ParsedFlags | undefined {
  const fold = (name: string): string => (spec.ignoreCase ? name.toLowerCase() : name)
  const known = spec.known.map(fold)
  const knownSet = new Set(known)
  const bool = new Set((spec.bool ?? []).map(fold))
  const optionalNumeric = new Set((spec.optionalNumeric ?? []).map(fold))
  const flags = new Map<string, string>()
  const positionals: string[] = []

  const store = (name: string, value: string): void => {
    flags.set(fold(name), value)
  }

  /** Records `name` and returns the index of the token it last consumed; undefined = error written. */
  const consume = (name: string, attached: string | undefined, i: number): number | undefined => {
    if (attached !== undefined) {
      if (optionalNumeric.has(fold(name))) {
        store(name, attached)
      } else if (bool.has(fold(name))) {
        const normalized = normalizeBoolSwitch(attached)
        if (normalized === undefined) {
          writeError(ctx, `Invalid value for ${name}: '${attached}' (expected true or false; 1 or 0 also accepted)`)
          return undefined
        }
        store(name, normalized)
      } else {
        store(name, attached)
      }
      return i
    }
    if (optionalNumeric.has(fold(name))) {
      const next = args[i + 1]
      if (next !== undefined && tryParseInt32(next) !== undefined) {
        store(name, next)
        return i + 1
      }
      store(name, '')
      return i
    }
    if (bool.has(fold(name))) {
      store(name, 'true')
      return i
    }
    const next = args[i + 1]
    if (next !== undefined && isArgValue(next)) {
      store(name, next)
      return i + 1
    }
    writeError(ctx, `Option ${name} requires a value`)
    return undefined
  }

  for (let i = 0; i < args.length; i++) {
    const arg = args[i]!
    // One option shape for both spellings (--xxx and -x), the same =value split —
    // a bare "-" and a bare negative number stay positionals (negative InstanceIds
    // are common).
    const isDoubleDash = arg.startsWith('--')
    const isSingleDash = !isDoubleDash && arg.length > 1 && arg.startsWith('-') && tryParseInt32(arg) === undefined
    if (isDoubleDash || isSingleDash) {
      const eq = arg.indexOf('=')
      const name = eq >= 0 ? arg.slice(0, eq) : arg
      if (!knownSet.has(fold(name))) {
        writeUnknownOption(ctx, name, known)
        return undefined
      }
      const next = consume(name, eq >= 0 ? arg.slice(eq + 1) : undefined, i)
      if (next === undefined) return undefined
      i = next
    } else {
      positionals.push(arg)
    }
  }
  return { flags, positionals }
}

/** First option found among `names` (aliases), or undefined when none is present. */
export function getFlag(parsed: ParsedFlags, ...names: string[]): string | undefined {
  for (const name of names) {
    const value = parsed.flags.get(name.toLowerCase())
    if (value !== undefined) return value
  }
  return undefined
}

/** A bool switch: absent → false; "true"/"false" → that value. An unparsable value
 * is reported and reads as false — never "present means true" by accident. */
export function getBoolFlag(ctx: RunContext, parsed: ParsedFlags, ...names: string[]): boolean {
  const raw = getFlag(parsed, ...names)
  if (raw === undefined) return false
  const normalized = normalizeBoolSwitch(raw)
  if (normalized === undefined) {
    writeError(ctx, `Invalid value for ${names[0]}: '${raw}' (expected true or false; 1 or 0 also accepted)`)
    return false
  }
  return normalized === 'true'
}

/** Outcome of a strict value parser: the value, or "already reported" (the caller returns). */
export type Parsed<T> = { readonly ok: true; readonly value: T } | { readonly ok: false }

/** int option: unchanged when absent, parsed when valid, reported when present but invalid. */
export function parseIntFlag(ctx: RunContext, raw: string | undefined, flagName: string, fallback: number): Parsed<number> {
  if (raw === undefined) return { ok: true, value: fallback }
  const value = tryParseInt32(raw)
  if (value === undefined) {
    writeError(ctx, `Invalid value for ${flagName}: '${raw}' (expected an integer)`)
    return { ok: false }
  }
  return { ok: true, value }
}

/** Same, for an int option whose default is "not given". */
export function parseNullableIntFlag(ctx: RunContext, raw: string | undefined, flagName: string): Parsed<number | null> {
  if (raw === undefined) return { ok: true, value: null }
  const value = tryParseInt32(raw)
  if (value === undefined) {
    writeError(ctx, `Invalid value for ${flagName}: '${raw}' (expected an integer)`)
    return { ok: false }
  }
  return { ok: true, value }
}

/** bool option that is NOT a switch (`--include-inactive`): unlike a switch it
 * rejects 1/0 — only true/false (case-insensitive) parse. */
export function parseBoolFlag(ctx: RunContext, raw: string | undefined, flagName: string, fallback: boolean): Parsed<boolean> {
  if (raw === undefined) return { ok: true, value: fallback }
  const value = tryParseBoolean(raw)
  if (value === undefined) {
    writeError(ctx, `Invalid value for ${flagName}: '${raw}' (expected true or false)`)
    return { ok: false }
  }
  return { ok: true, value }
}

/** int.TryParse: optional surrounding white space — only the ASCII kind (space and
 * the controls U+0009-U+000D: the number parser does not take char.IsWhiteSpace's
 * whole set, so an NBSP makes it fail) —, optional sign, ASCII digits, int32 range. */
export function tryParseInt32(text: string): number | undefined {
  const trimmed = trimNumberWhite(text)
  if (!/^[+-]?[0-9]+$/.test(trimmed)) return undefined
  const negative = trimmed.startsWith('-')
  const digits = trimmed.slice(negative || trimmed.startsWith('+') ? 1 : 0).replace(/^0+(?=[0-9])/, '')
  if (digits.length > 10) return undefined
  const magnitude = Number(digits)
  if (magnitude > (negative ? 2147483648 : 2147483647)) return undefined
  return magnitude === 0 ? 0 : negative ? -magnitude : magnitude
}

/** bool.TryParse: "true"/"false" (case-insensitive), optionally surrounded by white space. */
export function tryParseBoolean(text: string): boolean | undefined {
  const trimmed = dotnetTrim(text).toLowerCase()
  return trimmed === 'true' ? true : trimmed === 'false' ? false : undefined
}

/** A space-form option value: anything not starting with "-", or a negative number. */
function isArgValue(text: string): boolean {
  return !text.startsWith('-') || tryParseInt32(text) !== undefined
}

/** Legal values of a bool switch assignment, normalized to "true"/"false". */
function normalizeBoolSwitch(raw: string): 'true' | 'false' | undefined {
  switch (raw.toLowerCase()) {
    case 'true':
    case '1':
      return 'true'
    case 'false':
    case '0':
      return 'false'
    default:
      return undefined
  }
}

function writeUnknownOption(ctx: RunContext, option: string, known: readonly string[]): void {
  let suggestion: string | undefined
  let minDist = Infinity
  for (const candidate of known) {
    const dist = levenshtein(option, candidate)
    if (dist < minDist && dist <= 3) {
      minDist = dist
      suggestion = candidate
    }
  }
  writeError(ctx, suggestion === undefined ? `Unknown option: ${option}` : `Unknown option: ${option}. Did you mean ${suggestion}?`)
}

/** Case-insensitive Levenshtein distance over UTF-16 code units (the same algorithm
 * as the Unity package's FuzzyHint.Distance, for the same "did you mean" purpose). */
export function levenshtein(a: string, b: string): number {
  // split('') = UTF-16 code units, the unit the C# side counts.
  const left = a.split('').map((c) => c.toLowerCase())
  const right = b.split('').map((c) => c.toLowerCase())
  // Row 0 of the DP table: distance from "" to each prefix of `b`.
  let previous = Array.from({ length: right.length + 1 }, (_c, j) => j)
  for (let i = 1; i <= left.length; i++) {
    const current: number[] = [i]
    for (let j = 1; j <= right.length; j++) {
      const substitution = previous[j - 1]! + (left[i - 1] === right[j - 1] ? 0 : 1)
      current[j] = Math.min(substitution, previous[j]! + 1, current[j - 1]! + 1)
    }
    previous = current
  }
  return previous[right.length]!
}
