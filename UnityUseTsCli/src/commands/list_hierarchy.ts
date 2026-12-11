/** `list_hierarchy` (alias `lh`) — the scene tree, or a Prefab asset's, as a tree. */

import { getBoolFlag, getFlag, parseBoolFlag, parseFlags, parseNullableIntFlag, parseIntFlag } from '../args.ts'
import { ExitNow } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { emitRawJson, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { isFilled, sendToUnity } from './shared.ts'

export const listHierarchyCommand: UnityCommand = {
  validate: () => true,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, {
      known: ['--id', '--instance_id', '--depth', '--include-inactive', '--asset', '--asset_path', '--show-id', '--scripts-only', '--include-prefab-info'],
      bool: ['--show-id', '--scripts-only', '--include-prefab-info'],
      ignoreCase: true,
    })
    if (parsed === undefined) return

    const path = parsed.positionals[0] ?? null
    // The id is always shown (as the MCP shows it); --show-id stays accepted for older callers
    const showId = true
    const scriptsOnly = getBoolFlag(ctx, parsed, '--scripts-only')
    const includePrefabInfo = getBoolFlag(ctx, parsed, '--include-prefab-info')

    const instanceId = parseNullableIntFlag(ctx, getFlag(parsed, '--id', '--instance_id'), '--id')
    if (!instanceId.ok) return
    const depth = parseIntFlag(ctx, getFlag(parsed, '--depth'), '--depth', 1)
    if (!depth.ok) return
    const includeInactive = parseBoolFlag(ctx, getFlag(parsed, '--include-inactive'), '--include-inactive', true)
    if (!includeInactive.ok) return
    const assetPath = getFlag(parsed, '--asset', '--asset_path') ?? null

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(ctx, connection, 'list_hierarchy', {
        path,
        instance_id: instanceId.value,
        depth: depth.value,
        include_inactive: includeInactive.value,
        asset_path: assetPath,
        scripts_only: scriptsOnly,
        include_prefab_info: includePrefabInfo,
      })
      if (response === null) return
      printHierarchy(ctx, response, showId, scriptsOnly, isFilled(assetPath), includePrefabInfo)
    })
  },
}

function printHierarchy(
  ctx: RunContext,
  frame: string,
  showId: boolean,
  scriptsOnly: boolean,
  isAssetQuery: boolean,
  includePrefabInfo: boolean,
): void {
  if (emitRawJson(ctx, frame)) return
  if (processResponse(ctx, frame)) return

  try {
    const root = JsonElement.parse(frame)
    const result = root.get('result')
    const children = result.kind === 'object' ? result.get('children') : JsonElement.UNDEFINED
    if (children.kind !== 'array') {
      // Not the shape a tree is printed from: the document itself
      ctx.out(root.toString())
      return
    }

    const list = children.items()
    if (isAssetQuery && list.length === 1) {
      // An asset's root is the object that was asked for: no tree connector, its children follow
      printObject(ctx, list[0]!, '', true, showId, scriptsOnly, includePrefabInfo, true)
      return
    }
    list.forEach((child, index) => {
      printObject(ctx, child, '', index === list.length - 1, showId, scriptsOnly, includePrefabInfo)
    })
  } catch (error) {
    if (error instanceof ExitNow || !(error instanceof JsonSyntaxError)) throw error
    ctx.out(frame)
  }
}

function printObject(
  ctx: RunContext,
  obj: JsonElement,
  prefix: string,
  isLast: boolean,
  showId: boolean,
  scriptsOnly: boolean,
  includePrefabInfo: boolean,
  isRoot = false,
): void {
  const name = obj.property('name').readString() ?? '?'
  const idProperty = obj.get('instance_id')
  const instanceId = idProperty.kind === 'undefined' ? 0 : idProperty.getInt32()
  const active = obj.property('active').getBoolean()
  const childCount = obj.property('childCount').getInt32()

  // Which components to list behind the name
  let compList = ''
  const details = obj.get('component_details')
  const components = obj.get('components')
  if (scriptsOnly && details.kind === 'array' && details.length > 0) {
    // scripts_only answers with component_details, enabled state included
    const parts: string[] = []
    for (const detail of details.items()) {
      const typeProperty = detail.get('type')
      const type = typeProperty.kind === 'undefined' ? null : typeProperty.readString()
      if (!isFilled(type)) continue
      parts.push(detail.get('enabled').kind === 'true' ? `${type} (enabled)` : `${type} (disabled)`)
    }
    if (parts.length > 0) compList = ` [${parts.join(', ')}]`
  } else if (components.kind === 'array') {
    const names = components.items().map((component) => component.readString()).filter((c): c is string => isFilled(c) && c !== 'Transform')
    if (names.length > 0) compList = ` [${names.join(', ')}]`
  }

  // Status and id share one parenthesized note (component lists are the square brackets)
  const infoParts: string[] = []
  if (showId && instanceId !== 0) infoParts.push(`id: ${instanceId}`)
  if (!active) infoParts.push('inactive')

  // The prefab-instance tag, filled when include_prefab_info was asked for
  let prefabPathTag: string | null = null
  if (includePrefabInfo && obj.get('is_prefab_instance').kind === 'true') {
    const prefabType = stringProperty(obj, 'prefab_asset_type')
    const status = stringProperty(obj, 'prefab_instance_status')
    const nearest = stringProperty(obj, 'nearest_prefab_instance_root')
    const outermost = stringProperty(obj, 'outermost_prefab_instance_root')
    const isNested = isFilled(nearest) && isFilled(outermost) && nearest !== outermost
    let tag = prefabType === 'Variant' ? 'prefab variant' : prefabType === 'Regular' ? 'prefab' : prefabType === 'Model' ? 'model prefab' : 'prefab'
    if (isNested) tag = `nested ${tag}`
    if (isFilled(status) && status === 'Disconnected') tag += ', disconnected'
    infoParts.push(tag)
    // The asset path is a note of its own, after the tag
    prefabPathTag = stringProperty(obj, 'prefab_asset_path')
  }

  const infoTag = infoParts.length > 0 ? ` (${infoParts.join(', ')})` : ''
  const assetTag = prefabPathTag !== null ? `  (${prefabPathTag})` : ''

  // The root of an asset query has no tree connector
  const connector = isRoot ? '' : isLast ? '└── ' : '├── '

  ctx.out(`${prefix}${connector}${name}${infoTag}${compList}${assetTag}`)

  if (childCount > 0) {
    const childPrefix = isRoot ? '' : `${prefix}${isLast ? '    ' : '│   '}`
    const children = obj.get('children')
    if (children.kind === 'array' && children.length > 0) {
      // The children came with the response
      const list = children.items()
      list.forEach((child, index) => {
        printObject(ctx, child, childPrefix, index === list.length - 1, showId, scriptsOnly, includePrefabInfo)
      })
    } else {
      // Left out: by the depth limit, or by a filter
      const depthLimited = obj.get('children_truncated').kind === 'true'
      const note = depthLimited ? ', depth-limited — increase --depth to expand' : ', filtered out by --include-inactive/--scripts-only'
      ctx.out(`${childPrefix}└── (${childCount} children${note})`)
    }
  }
}
