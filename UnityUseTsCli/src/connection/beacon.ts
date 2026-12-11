/** LAN discovery, client side (UnityUseCore's `UdpBeaconListener`): send one
 * probe to the discovery port and collect the Players that answer.
 *
 * The socket binds a RANDOM port and only receives unicast replies to its own
 * probe. Binding the well-known port to listen for unsolicited beacons is what
 * makes Windows pop its firewall dialog the first time a Player broadcasts —
 * this shape never does.
 *
 * Both ends must opt in: the Player needs "Enable Lan Discovery" on its
 * UnityUseRuntimeServer, and the caller must pass --include-lan. Nothing here
 * runs otherwise.
 */

import { createSocket, type Socket } from 'node:dgram'
import type { RunContext } from '../context.ts'
import type { PipeInfo } from './types.ts'

export const BEACON_PORT = 19_876
const PROBE_MAGIC = 'UNITYUSE_PROBE_V2'

export const BEACON_DISCOVER_MS = 2_000

/** Players on the LAN that answer the probe, de-duplicated by host:port. */
export async function beaconDiscover(ctx: RunContext, query: string | null, timeoutMs: number = BEACON_DISCOVER_MS): Promise<PipeInfo[]> {
  const results: PipeInfo[] = []
  const seen = new Set<string>()
  const needle = query === null || query === '' ? null : query.toLowerCase()
  const socket = createSocket({ type: 'udp4' })
  try {
    socket.on('error', () => {})
    // Random port (0.0.0.0:0): only unicast replies to our own probe arrive here.
    await new Promise<void>((resolve, reject) => {
      socket.once('error', reject)
      socket.bind(0, '0.0.0.0', () => {
        socket.removeListener('error', reject)
        resolve()
      })
    })
    socket.setBroadcast(true)
    socket.on('message', (data) => {
      const info = parseBeacon(new TextDecoder('utf-8').decode(data))
      if (info === null) return
      const key = `${info.host}:${info.port}`
      if (seen.has(key)) return
      seen.add(key)
      if (needle === null || info.name.toLowerCase().includes(needle) || info.projectName.toLowerCase().includes(needle)) {
        results.push(info)
      }
    })
    await new Promise<void>((resolve, reject) => {
      socket.send(Buffer.from(PROBE_MAGIC, 'ascii'), BEACON_PORT, '255.255.255.255', (error) => (error ? reject(error) : resolve()))
    })
    await new Promise<void>((resolve) => setTimeout(resolve, timeoutMs))
  } catch (error) {
    // The probe could not even be sent (no adapter, a stack error): skip discovery — the local result is unaffected
    ctx.err(`[UdpBeaconListener] probe failed: ${error instanceof Error ? error.message : String(error)}`)
  } finally {
    socket.close()
  }
  return results
}

/** One beacon line → an instance; null when host or port is missing. The wire
 * version slot reads as 1 when the beacon has no such key (a pre-slot Player). */
export function parseBeacon(json: string): PipeInfo | null {
  const name = extractValue(json, 'name')
  const host = extractValue(json, 'host')
  const portText = extractValue(json, 'port')
  const product = extractValue(json, 'product')
  const versionText = extractValue(json, 'version')

  if (host === null || host === '') return null
  const port = tryInt(portText)
  if (port === null) return null

  return {
    name: name ?? 'unknown',
    projectName: product ?? name ?? 'unknown',
    host,
    port,
    version: tryInt(versionText) ?? 1,
    projectPath: null,
    unityVersion: null,
    isEditor: null,
    responding: null,
  }
}

/** `"<key>":"<value>"` (case-insensitive), or the bare number after `"<key>":`
 * when the value is not quoted. */
function extractValue(json: string, key: string): string | null {
  const quoted = `"${key}":"`
  let start = json.search(new RegExp(escapeRegExp(quoted), 'i'))
  if (start < 0) {
    const numeric = `"${key}":`
    const from = json.search(new RegExp(escapeRegExp(numeric), 'i'))
    if (from < 0) return null
    let end = from + numeric.length
    while (end < json.length && (json.charCodeAt(end)! >= 48 && json.charCodeAt(end)! <= 57 || json[end] === '-')) end++
    return json.slice(from + numeric.length, end)
  }
  start += quoted.length
  const end = json.indexOf('"', start)
  if (end < 0) return null
  return json.slice(start, end)
}

function tryInt(text: string | null): number | null {
  if (text === null || !/^[+-]?[0-9]+$/.test(text)) return null
  const value = Number(text)
  return Number.isInteger(value) && value >= -2147483648 && value <= 2147483647 ? value : null
}

function escapeRegExp(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}
