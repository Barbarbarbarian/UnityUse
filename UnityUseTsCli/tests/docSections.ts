/** The documentation commands as an engine prints them.
 *
 * A chapter's text is the repository's own file under Docs/Embedded — what the C#
 * engine embeds and this engine reads — so it is never recorded in a golden: the
 * files change with every other commit, and freezing 250 KB of them would teach
 * nothing about either engine. What is checked, per engine, is that it prints the
 * file AS IT IS, for every chapter and every spelling of a section name that
 * selects one:
 *
 *   - this engine, in process ........... tests/moreTools.test.ts
 *   - the C# engine, on every recording . tests/record-golden.ts (CI's included)
 *   - the built bundle, where the files live in references/ instead of the
 *     repository ................................ tests/smoke-bundle.ts
 *
 * What stays with the goldens (the docs-* cases in golden-cases.ts) is everything
 * that is not a chapter's text: the unknown-section error, the argument check. */

import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'

const EMBEDDED = fileURLToPath(new URL('../../Docs/Embedded/', import.meta.url))

export interface DocPrinting {
  readonly argv: readonly string[]
  /** The chapter printed, under Docs/Embedded. */
  readonly file: string
  /** `workflow` goes through Console.WriteLine — a newline of its own after the
   * text; the reference commands through Console.Write — nothing added. */
  readonly addsNewline: boolean
}

export const DOC_PRINTINGS: readonly DocPrinting[] = [
  // workflow: any arguments are accepted and ignored; --json changes nothing
  { argv: ['workflow'], file: 'workflow/overview.md', addsNewline: true },
  { argv: ['--json', 'workflow'], file: 'workflow/overview.md', addsNewline: true },
  { argv: ['workflow', 'extra', 'arguments'], file: 'workflow/overview.md', addsNewline: true },
  // script_ref: every chapter, by name
  { argv: ['script_ref'], file: 'script_ref/overview.md', addsNewline: false },
  { argv: ['script_ref', 'overview'], file: 'script_ref/overview.md', addsNewline: false },
  { argv: ['script_ref', 'builtin'], file: 'script_ref/builtin.md', addsNewline: false },
  { argv: ['script_ref', 'csharp_diff'], file: 'script_ref/csharp_diff.md', addsNewline: false },
  { argv: ['script_ref', 'safety'], file: 'script_ref/safety.md', addsNewline: false },
  { argv: ['script_ref', 'addon'], file: 'script_ref/addon.md', addsNewline: false },
  // A blank section name is the overview. The name is a catalog key: matched
  // without regard to case, trimmed, without its slashes.
  { argv: ['script_ref', '  '], file: 'script_ref/overview.md', addsNewline: false },
  { argv: ['script_ref', 'SAFETY'], file: 'script_ref/safety.md', addsNewline: false },
  { argv: ['script_ref', 'Safety '], file: 'script_ref/safety.md', addsNewline: false },
  { argv: ['script_ref', '/safety/'], file: 'script_ref/safety.md', addsNewline: false },
  // usl_ref
  { argv: ['usl_ref'], file: 'usl_ref/overview.md', addsNewline: false },
  { argv: ['usl_ref', 'reference'], file: 'usl_ref/reference.md', addsNewline: false },
  { argv: ['usl_ref', 'examples'], file: 'usl_ref/examples.md', addsNewline: false },
]

/** What an engine prints for one of these: the file's text, a byte-order mark
 * consumed, the file's own line endings. */
export function docPrintingText(printing: DocPrinting): string {
  return readFileSync(join(EMBEDDED, printing.file), 'utf-8').replace(/^\uFEFF/, '') + (printing.addsNewline ? '\n' : '')
}

/** Every printing run through `run` (an engine's process: exit code — null when a
 * signal ended it — and stdout), each one reported whose stdout is not its file's
 * text — line endings aside, the C# engine embeds a Windows checkout's — or that
 * did not exit 0. Empty is all of them good. */
export async function docPrintingProblems(
  run: (argv: readonly string[]) => Promise<{ readonly status: number | null; readonly stdout: string }>,
): Promise<string[]> {
  const problems: string[] = []
  for (const printing of DOC_PRINTINGS) {
    const outcome = await run(printing.argv)
    const expected = docPrintingText(printing).replace(/\r\n/g, '\n')
    const actual = outcome.stdout.replace(/\r\n/g, '\n')
    if (outcome.status !== 0 || actual !== expected) {
      const at = [...expected].findIndex((character, index) => actual[index] !== character)
      problems.push(
        `UnityUse ${printing.argv.join(' ')}: exit ${outcome.status}, ${actual.length} characters of stdout — `
          + `expected exit 0 and the ${expected.length} characters of Docs/Embedded/${printing.file}`
          + (at >= 0 ? ` (first difference at character ${at + 1})` : ''),
      )
    }
  }
  return problems
}
