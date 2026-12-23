/** NU-190 triage for the "no instances" failure paths (scan / pair / auto-pair):
 * an editor that is running with zero UnityUse pipes used to print the same
 * "Make sure Unity Editor is running" as a machine with no editor at all —
 * an agent's only signal said the editor was off, so it looped on editor checks
 * while the real fix was installing the package. Wording is identical to the C#
 * engine's UnityPresence (the golden cases lock both engines to the same strings). */

import { spawnSync } from 'node:child_process'
import type { RunContext } from '../context.ts'

/** Test seam for the golden rig: UNITYUSE_TEST_UNITY_RUNNING=0|1 pins the probe
 * so the failure texts are recordable on machines with or without a live editor
 * (the rig scrubs the ambient value, then sets it explicitly per case).
 * "probably" covers the indistinguishable shapes: package installed but the
 * service disabled, editor still loading, non-UnityUse project open. */
export function isUnityRunning(ctx: RunContext): boolean {
  const forced = ctx.env['UNITYUSE_TEST_UNITY_RUNNING']
  if (forced === '0') return false
  if (forced === '1') return true
  if (process.platform === 'win32') {
    const r = spawnSync('tasklist', ['/FI', 'IMAGENAME eq Unity.exe', '/FO', 'CSV', '/NH'], { encoding: 'utf8', timeout: 5000 })
    // tasklist exits 0 with an empty listing (the INFO line never names Unity.exe);
    // tool missing / timeout -> status null -> report "not running" (the old text)
    return r.status === 0 && (r.stdout ?? '').includes('Unity.exe')
  }
  const r = spawnSync('pgrep', ['-x', 'Unity'], { timeout: 5000 })
  return r.status === 0
}

export function noInstancesMessage(unityRunning: boolean): string {
  return unityRunning
    ? 'Unity Editor is running, but no UnityUse pipe was found — the UnityUse package is probably '
      + 'not installed in the open project(s). Install the package (docs: '
      + 'https://github.com/Barbarbarbarian/UnityUse#getting-started) and reopen/reload the project.'
    : 'No Unity instances found. Make sure Unity Editor is running.'
}
