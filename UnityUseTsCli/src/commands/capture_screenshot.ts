/** `capture_screenshot` (alias `ss`) — capture the Scene or the Game view.
 *
 * Synchronous paths answer with the file on disk. The asynchronous ones (Game view,
 * a targeted Scene view, a Runtime Player) answer with a task id and the path the
 * file will have: the task's completion marker is the verdict, a file that shows up
 * locally is only a convenience. */

import { existsSync, statSync } from 'node:fs'
import { lookup } from 'node:dns/promises'
import type { LookupAddress } from 'node:dns'
import { hostname } from 'node:os'
import { resolve } from 'node:path'
import { getFlag, parseIntFlag, parseFlags, parseNullableIntFlag } from '../args.ts'
import type { RunContext } from '../context.ts'
import { writeError } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import type { LiveConnection } from '../connection/manager.ts'
import { dotnetTrim, tryParseSingle } from '../dotnetText.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { isFilled, jsonObject, jsonString, parseTimeoutFlagMs, sendToUnity, taskAnchor, wireSingle } from './shared.ts'

/** How long a scheduled screenshot's file is given to show up locally. */
const FILE_WAIT_MS = 10_000
const FILE_POLL_MS = 300

export const captureScreenshotCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, {
      known: ['--output', '--output_path', '--id', '--instance_id', '--view', '--grid', '--at', '--timeout'],
      optionalNumeric: ['--grid'],
      ignoreCase: true,
    })
    if (parsed === undefined) return

    const targetPath = parsed.positionals[0] ?? null
    const instanceId = parseNullableIntFlag(ctx, getFlag(parsed, '--id', '--instance_id'), '--id')
    if (!instanceId.ok) return
    // The client's wire wait: the offscreen fallback of a background Editor can exceed the default
    const timeoutMs = parseTimeoutFlagMs(ctx, getFlag(parsed, '--timeout'))
    if (timeoutMs < 0) return
    const outputPath = getFlag(parsed, '--output', '--output_path') ?? null

    // A misspelled view used to fall silent on "scene" — a request for the game picture got the editor's
    let view = 'scene'
    const viewText = getFlag(parsed, '--view')
    if (isFilled(viewText)) {
      const asked = dotnetTrim(viewText).toLowerCase()
      if (asked !== 'scene' && asked !== 'game') {
        writeError(ctx, `Invalid value for --view: '${viewText}' (expected 'scene' or 'game')`)
        return
      }
      view = asked
    }

    let grid: number | null = null
    if (parsed.flags.has('--grid')) {
      const spacing = getFlag(parsed, '--grid')!
      if (spacing === '') grid = 100
      else {
        const parsedSpacing = parseIntFlag(ctx, spacing, '--grid', 0)
        if (!parsedSpacing.ok) return
        grid = parsedSpacing.value
      }
      if (grid <= 0) {
        writeError(ctx, `Invalid value for --grid: '${spacing}' (expected a positive pixel spacing)`)
        return
      }
    }

    let atX: number | null = null
    let atY: number | null = null
    const at = getFlag(parsed, '--at')
    if (isFilled(at)) {
      const parts = at.split(',')
      const x = parts.length === 2 ? tryParseSingle(parts[0]!) : undefined
      const y = parts.length === 2 ? tryParseSingle(parts[1]!) : undefined
      if (x === undefined || y === undefined) {
        writeError(ctx, `Invalid --at format '${at}'. Expected --at=x,y (e.g. --at=960,540)`)
        return
      }
      atX = x
      atY = y
    }

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(
        ctx,
        connection,
        'capture_screenshot',
        jsonObject([
          ['target_path', jsonString(targetPath)],
          ['target_instance_id', instanceId.value === null ? 'null' : String(instanceId.value)],
          ['output_path', jsonString(outputPath)],
          ['view', jsonString(view)],
          ['grid', grid === null ? 'null' : String(grid)],
          ['at_x', atX === null ? 'null' : wireSingle(atX)],
          ['at_y', atY === null ? 'null' : wireSingle(atY)],
        ]),
        timeoutMs,
      )
      if (response === null) return
      await printScreenshotResult(ctx, response, await connectionIsRemote(connection))
    })
  },
}

/** ConnectionManager.IsRemote: a TCP target whose host is not this machine. The
 * names are checked as written; anything else is resolved and compared with the
 * machine's own addresses — a Player on this same machine is "local". */
export async function connectionIsRemote(connection: LiveConnection): Promise<boolean> {
  const host = connection.tcpHost
  if (host === null) return false
  if (host === 'localhost' || host === '127.0.0.1' || host === '::1') return false
  try {
    const [theirs, ours] = await Promise.all([lookup(host, { all: true }), lookup(hostname(), { all: true })])
    const local = new Set(ours.map((entry) => flatten(entry)))
    return !theirs.some((entry) => local.has(flatten(entry)))
  } catch {
    return true
  }
}

/** An IPv4-mapped IPv6 address is the IPv4 address (.NET's IPAddress.Equals says so too). */
function flatten(entry: LookupAddress): string {
  return entry.address.toLowerCase().replace(/^::ffff:/, '')
}

/** The screenshot result, in text mode. `fileWaitMs` is how long a scheduled file is
 * given to appear (ten seconds; a test can shorten it). */
export async function printScreenshotResult(
  ctx: RunContext,
  frame: string,
  isRemote: boolean,
  fileWaitMs: number = FILE_WAIT_MS,
): Promise<void> {
  if (emitRawJson(ctx, frame)) return
  if (processResponse(ctx, frame)) return

  try {
    const root = JsonElement.parse(frame)
    const result = root.get('result')
    if (result.kind !== 'undefined') {
      // A verdict of its own: the command answered, the capture did not work
      if (result.get('success').kind === 'false') {
        const error = result.get('error')
        writeError(ctx, error.kind === 'undefined' ? 'Screenshot failed' : (error.readString() ?? 'Unknown error'), 'unity')
        return
      }

      const filePathElement = result.get('file_path')
      const filePath = filePathElement.kind === 'undefined' ? null : filePathElement.readString()

      const anchor = taskAnchor(root, result)
      if (anchor !== null) {
        ctx.out(`Task: ${anchor.taskId}`)
        ctx.out(`Wait: UnityUse await_log --filter "task completed id=${anchor.taskId}" --since "${anchor.timestamp}"`)
      }

      // Scheduled: the file is not written yet
      const message = result.get('message')
      const scheduled = message.kind === 'string' ? message.getString() : null

      if (filePath !== null) {
        if (isRemote) {
          // The file is on the other machine: no checking for it here
          ctx.out(`Screenshot scheduled (remote): ${filePath}`)
        } else if (scheduled !== null) {
          ctx.out(`Screenshot scheduled (async): ${filePath}`)
          if (await waitForFileWritten(resolve(ctx.cwd, filePath), fileWaitMs)) ctx.out(`Screenshot saved: ${filePath}`)
          else ctx.out('File not visible locally yet — use the Task status/marker above for the authoritative result.')
        } else {
          ctx.out(`Screenshot saved: ${filePath}`)
        }
      } else {
        ctx.out('Screenshot captured successfully')
      }
      return
    }

    // No result wrapper: the file path sits on the response itself
    const filePathElement = root.get('file_path')
    if (filePathElement.kind !== 'undefined') {
      ctx.out(`Screenshot saved${isRemote ? ' (remote)' : ''}: ${filePathElement.readString()}`)
    } else {
      ctx.out('Screenshot captured successfully')
    }
  } catch (error) {
    if (!(error instanceof JsonSyntaxError)) throw error
    ctx.out(frame)
  }
}

/** Whether the file has shown up with something in it. The Editor writes a Game view
 * capture at the end of a frame, which never comes while it is unfocused or
 * minimized — hence the bound. */
async function waitForFileWritten(path: string, timeoutMs: number): Promise<boolean> {
  const deadline = Date.now() + timeoutMs
  for (;;) {
    try {
      // Something in it, the first time it is seen: not half written
      if (existsSync(path) && statSync(path).isFile() && statSync(path).size > 0) return true
    } catch {
      // Being written right now, or gone again: ask once more
    }
    if (Date.now() >= deadline) return false
    await new Promise((resolvePromise) => setTimeout(resolvePromise, FILE_POLL_MS))
  }
}
