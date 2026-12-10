/** `version` — the CLI's own facts. Purely local, never connects, always exit 0.
 *
 * The version of the UnityUse package inside the connected project is NOT here;
 * that is `status` (editor.package_version). Reporting both is how an agent tells
 * "the CLI was updated, the project still has the old package".
 */

import { BUILD, VERSION } from './buildInfo.ts'
import type { RunContext } from './context.ts'
import { stringifyJson } from './jsonText.ts'

/** Wire protocol this client speaks — the default value of the request and response version slots. */
export const PROTOCOL_VERSION = 1

export function printVersion(ctx: RunContext): void {
  if (ctx.jsonMode) {
    ctx.out(stringifyJson({ cli_version: VERSION, build: BUILD, protocol_version: PROTOCOL_VERSION }))
    return
  }
  ctx.out(`UnityUse ${VERSION} (build ${BUILD}) — protocol ${PROTOCOL_VERSION}`)
  ctx.out('The version of the UnityUse package inside the connected project is reported by: status (editor.package_version)')
}
