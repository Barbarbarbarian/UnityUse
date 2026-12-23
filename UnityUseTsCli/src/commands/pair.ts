/** `pair` — choose the instance the commands of this directory talk to, and
 * save the choice to `.unityuse/connection`. */

import { getBoolFlag, getFlag, parseFlags } from '../args.ts'
import { writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { reportConfigDirCreated } from '../connection/autoConnect.ts'
import { saveConnection } from '../connection/config.ts'
import { connectPipe, connectTcp, scanPipesEnriched } from '../connection/manager.ts'
import { formatCandidates, resolvePairTarget, splitHostPort } from '../connection/pairing.ts'
import { isRemote } from '../connection/types.ts'
import { isUnityRunning, noInstancesMessage } from '../connection/unityPresence.ts'
import type { ConnectResult } from '../connection/types.ts'
import type { UnityCommand } from './index.ts'
import { isFilled, writeJson } from './shared.ts'

export const pairCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, {
      known: ['--include-lan', '--token'],
      bool: ['--include-lan'],
      ignoreCase: true,
    })
    if (parsed === undefined) return

    const targetArg = parsed.positionals[0] ?? null
    const includeLan = getBoolFlag(ctx, parsed, '--include-lan')
    const token = getFlag(parsed, '--token') ?? null

    // host:port needs no scan: connect directly. (Splitting and saving here, in
    // one place, is what keeps host and port in the saved file — an earlier
    // TCP branch stored the name only and the config read back as "not TCP".)
    if (targetArg !== null) {
      const hostPort = splitHostPort(targetArg)
      if (hostPort !== null) {
        const [host, port] = hostPort
        const direct = await connectTcp(ctx, host, port, true, token)
        if (direct.result.success) {
          reportConfigDirCreated(ctx, saveConnection(ctx, { name: targetArg, host, port, token, projectPath: direct.result.projectPath }))
          printConnectionInfo(ctx, direct.result)
          return
        }
        writeError(ctx, `Pairing failed: ${direct.result.error}`, 'connection')
        return
      }
    }

    // Everything else (nothing / a pipe name / a project path / a project name):
    // an enriched scan, then one resolver for them all
    const probed = await scanPipesEnriched(ctx, null, includeLan)
    const target = resolvePairTarget(ctx.cwd, targetArg, probed)

    switch (target.kind) {
      case 'none':
        // NU-190: triage the message (editor running with zero pipes -> point at
        // the package install, not at "editor not running")
        writeError(ctx, noInstancesMessage(isUnityRunning(ctx)), 'connection')
        return
      case 'not-found':
        writeError(
          ctx,
          `No live instance matches '${targetArg}'. Live instance(s):\n${formatCandidates(probed)}\n`
          + 'Accepted: full pipe name | project path (exact/suffix/basename) | host:port',
          'connection',
        )
        return
      case 'ambiguous':
        // Several candidates is the "needs an explicit choice" failure: list them
        // with their project paths. type=connection (exit 3) — it can only
        // succeed once a unique target is given.
        writeError(
          ctx,
          `${target.candidates.length} live instances match`
          + (targetArg !== null ? ` '${targetArg}'` : ' (the working directory does not uniquely identify one)')
          + ` — specify one: pair <project-path-or-pipe-name>\n${formatCandidates(target.candidates)}`,
          'connection',
        )
        return
      default:
        break
    }

    const pipe = target.pipe!
    // Said out loud: which project (and path), why it was picked, how many others
    // are live — a wrong target is visible the moment it happens
    const why =
      target.kind === 'cwd-unique' ? 'matches the current working directory'
        : target.kind === 'by-path' ? 'matched by project path'
          : target.kind === 'by-name' ? 'matched by project name'
            : target.kind === 'exact-pipe' ? 'matched by pipe name'
              : 'the only instance'
    ctx.err(
      `Pairing with: ${pipe.projectName} (${pipe.projectPath ?? pipe.name}) — ${why}`
      + (probed.length > 1 ? ` — ${probed.length - 1} other instance(s) live` : ''),
    )

    if (isRemote(pipe)) {
      const tcp = await connectTcp(ctx, pipe.host!, pipe.port!, true, token)
      if (tcp.result.success) {
        reportConfigDirCreated(
          ctx,
          saveConnection(ctx, { name: `${pipe.host}:${pipe.port}`, host: pipe.host, port: pipe.port, token, projectPath: tcp.result.projectPath }),
        )
        printConnectionInfo(ctx, tcp.result)
        return
      }
      writeError(ctx, `Pairing failed: ${tcp.result.error}`, 'connection')
      return
    }

    const result = await connectPipe(ctx, pipe.name, true)
    if (result.result.success) {
      reportConfigDirCreated(ctx, saveConnection(ctx, { name: pipe.name, host: null, port: null, token, projectPath: result.result.projectPath }))
      printConnectionInfo(ctx, result.result)
      return
    }
    writeError(ctx, `Pairing failed: ${result.result.error}`, 'connection')
  },
}

/** Connection facts plus the project's addon summary (the same content the MCP
 * `pair` returns). The addon list comes from ping(include_addons=true); a Runtime
 * Player has no addons. */
function printConnectionInfo(ctx: RunContext, result: ConnectResult): void {
  // --json: the standard envelope, like every Unity command (pair once printed
  // human text on stdout and broke "stdout is always one parseable JSON document")
  if (ctx.jsonMode) {
    writeJson(ctx, { id: null, success: true, result: connectResultJson(result) })
    return
  }

  ctx.out(result.isEditor ? `Paired with Unity project: ${result.projectName}` : `Paired with remote Player: ${result.projectName}`)
  if (isFilled(result.projectPath)) ctx.out(`Project path: ${result.projectPath}`)
  if (isFilled(result.unityVersion)) ctx.out(`Unity version: ${result.unityVersion}`)
  if (isFilled(result.renderPipeline)) ctx.out(`Render pipeline: ${result.renderPipeline}`)
  if (isFilled(result.currentScene)) ctx.out(`Current scene: ${result.currentScene}`)
  if (result.isPlaying) ctx.out('Play mode: Playing')
  // runInBackground=false: Play mode pauses as soon as the Editor loses focus —
  // anyone sampling or automating in the background has to know up front.
  if (!result.runInBackground) {
    ctx.out(
      'Run in background: DISABLED - play mode pauses when the editor window loses focus '
      + '(enable durably: execute_code "UnityUse.Editor.BackgroundRunManager.SetEnabled(true);")',
    )
  }
  // No Throttling only affects the foreground Editor/USL tick; an unfocused EditMode is throttled in every mode.
  if (result.isEditor && isFilled(result.editorInteractionMode) && result.editorInteractionMode !== 'no_throttling') {
    ctx.out(
      `Editor interaction mode: ${result.editorInteractionMode} (foreground-throttled) - `
      + "No Throttling only removes foreground idle waits; unfocused EditMode remains throttled in every mode "
      + "(Control Panel: 'Allow background run')",
    )
  }
  // Import form: a junction/symlink is live-linked to the source repo (whose
  // change scan occasionally misses files — force a reimport to be sure)
  if (result.isEditor && result.packageIsLink === true) {
    ctx.out(
      `Package import: ${result.packagePath} (junction/symlink - live-linked to the source repo; `
      + 'source edits need a forced reimport to be picked up reliably)',
    )
  } else if (result.isEditor && result.packageIsLink === false && isFilled(result.packagePath)) {
    ctx.out(`Package import: ${result.packagePath} (regular copy - source repo edits do NOT reach this editor)`)
  }

  // Addon summary: scanned from Assets/ + Packages/ by Unity
  if (result.addons !== null && result.addons.length > 0) {
    ctx.out(`\nAddons (${result.addons.length}): prefer reusing these via execute_script before writing a new script.`)
    for (const addon of result.addons) {
      const category = isFilled(addon.category) ? `[${addon.category}] ` : ''
      const description = isFilled(addon.description) ? ` - ${addon.description}` : ''
      ctx.out(`  ${category}${addon.name}${description}`)
    }
    ctx.out("(run 'list_addons' for parameters and paths)")
  }
}

/** The ConnectResult as the C# serializer writes it: its properties in
 * declaration order, snake_case — and the addons with it: AddonInfo and
 * AddonParameter go through the same naming policy (they are model objects on
 * this side, `default_value` on the wire and in the output, never the model's
 * own `defaultValue`). */
function connectResultJson(result: ConnectResult): unknown {
  return {
    success: result.success,
    project_name: result.projectName,
    unity_version: result.unityVersion,
    render_pipeline: result.renderPipeline,
    current_scene: result.currentScene,
    is_playing: result.isPlaying,
    run_in_background: result.runInBackground,
    editor_interaction_mode: result.editorInteractionMode,
    package_is_link: result.packageIsLink,
    package_path: result.packagePath,
    error: result.error,
    project_path: result.projectPath,
    is_editor: result.isEditor,
    addons:
      result.addons?.map((addon) => ({
        path: addon.path,
        name: addon.name,
        description: addon.description,
        category: addon.category,
        parameters:
          addon.parameters?.map((parameter) => ({
            name: parameter.name,
            type: parameter.type,
            default_value: parameter.defaultValue,
            description: parameter.description,
          })) ?? null,
      })) ?? null,
  }
}
