/** `workflow`, `script_ref`, `usl_ref` — the documentation, printed. No Unity needed.
 *
 * The C# engine carries `Docs/Embedded/` inside its binary as resources. This one
 * reads the same files — the repository's are the single source — from `references/`
 * next to its bundle (the build copies them there; a skill ships them with it) and,
 * when it runs from source, from the repository itself. */

import { findDocFile, listDocSections } from '../../../UnityUseTsCore/src/node/docs.ts'
import { DOC_ROOTS } from '../docsRoots.ts'
import { writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { dotnetTrim, isNullOrWhiteSpace } from '../dotnetText.ts'
import type { UnityCommand } from './index.ts'

const ROOTS = DOC_ROOTS

export const workflowCommand: UnityCommand = {
  // Any arguments are ignored, as in the C# engine
  validate: () => true,

  execute(_params, ctx) {
    ctx.out(read('workflow', undefined) ?? '# workflow guide unavailable')
  },
}

export const scriptRefCommand: UnityCommand = referenceCommand('script_ref')
export const uslRefCommand: UnityCommand = referenceCommand('usl_ref')

function referenceCommand(tool: string): UnityCommand {
  return {
    validate: (params) => params.length <= 1,

    execute(params, ctx) {
      const text = resolve(ctx, tool, params[0])
      // Console.Write: the file as it is, its own last newline included
      if (text !== null) ctx.write(text)
    },
  }
}

/** DocsCommandHelper.Resolve: the section asked for, else the overview, else
 * "unknown section" (reported; null). */
function resolve(ctx: RunContext, tool: string, section: string | undefined): string | null {
  if (section === undefined || isNullOrWhiteSpace(section)) {
    return read(tool, undefined) ?? `# ${tool} reference unavailable`
  }

  // The name is matched the way the C# catalog normalizes its key — and only against
  // the sections that exist. Nothing outside the catalog is looked up on disk: the C#
  // engine's disk fallback follows a ".." in the name when a Docs/Embedded sits where it
  // looks (a build inside the repository, the copy under Publish/); an installed
  // UnityUse.exe has none and refuses — the refusal is what a user sees, and so it is
  // the contract here (tests/moreTools.test.ts)
  const sections = listDocSections(ROOTS, tool) ?? []
  const key = catalogKey(tool, section)
  if (key === `${tool}/overview`) {
    const overview = read(tool, undefined)
    if (overview !== undefined) return overview
  } else {
    const name = sections.find((candidate) => key === `${tool}/${candidate}`)
    const content = name === undefined ? undefined : read(tool, name)
    if (content !== undefined) return content
  }

  writeError(ctx, `Unknown section '${section}' for ${tool}. Available: ${sections.join(', ')}`, 'cli')
  return null
}

/** DocCatalog.Get(tool, section) + Normalize: `tool/section` with the section's
 * leading slashes gone, trimmed, without slashes at either end, backslashes read as
 * slashes, lower-cased — in that order. */
function catalogKey(tool: string, section: string): string {
  const key = `${tool.replace(/\/+$/, '')}/${section.replace(/^\/+/, '')}`
  return dotnetTrim(key)
    .replace(/^\/+|\/+$/g, '')
    .replaceAll('\\', '/')
    .toLowerCase()
}

/** A chapter's text. A byte-order mark at the start is consumed, as the C# reader does. */
function read(tool: string, section: string | undefined): string | undefined {
  const content = findDocFile(ROOTS, tool, section)
  return content?.replace(/^\uFEFF/, '')
}
