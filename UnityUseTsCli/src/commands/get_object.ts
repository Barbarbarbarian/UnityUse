/** `get_object` (alias `go`) — one object in detail: a scene object, a Prefab asset
 * or a ScriptableObject, its components and their fields. */

import { getBoolFlag, getFlag, parseFlags, parseNullableIntFlag, tryParseInt32 } from '../args.ts'
import { ExitNow, writeError } from '../context.ts'
import type { RunContext } from '../context.ts'
import { runWithConnection } from '../connection/autoConnect.ts'
import { formatCustom } from '../dotnetNumber.ts'
import { emitRawJson, extractErrorMessage, processResponse, stringProperty } from '../envelope.ts'
import { JsonElement, JsonSyntaxError } from '../jsonElement.ts'
import type { UnityCommand } from './index.ts'
import { boolProperty, intProperty, isFilled, nullableBoolProperty, sendToUnity } from './shared.ts'

export const getObjectCommand: UnityCommand = {
  validate: (params) => params.length >= 1,

  async execute(params, ctx) {
    const parsed = parseFlags(ctx, params, {
      known: ['--id', '--instance_id', '--asset', '--asset_path', '--include-prefab-info', '--include-prefab-overrides', '--children', '--props'],
      bool: ['--include-prefab-info', '--include-prefab-overrides', '--children'],
      ignoreCase: true,
    })
    if (parsed === undefined) return

    let path = parsed.positionals[0] ?? null
    let includePrefabInfo = getBoolFlag(ctx, parsed, '--include-prefab-info')
    const includePrefabOverrides = getBoolFlag(ctx, parsed, '--include-prefab-overrides')
    const includeChildren = getBoolFlag(ctx, parsed, '--children')

    // --props=a,b,c: only the requested fields come back; the ones not found are listed
    let props: string[] | null = null
    const propsText = getFlag(parsed, '--props')
    if (propsText !== undefined && propsText.trim() !== '') {
      const names = propsText.split(',').map((name) => name.trim()).filter((name) => name !== '')
      props = names.length === 0 ? null : names
    }
    // --include-prefab-overrides implies --include-prefab-info
    if (includePrefabOverrides) includePrefabInfo = true

    const parsedId = parseNullableIntFlag(ctx, getFlag(parsed, '--id', '--instance_id'), '--id')
    if (!parsedId.ok) return
    let instanceId = parsedId.value
    const assetPath = getFlag(parsed, '--asset', '--asset_path') ?? null

    // A positional that is just a number is an InstanceId: `get_object -14568` is `--id=-14568`
    // (a negative InstanceId is the norm for scene objects)
    if (instanceId === null && assetPath === null && path !== null) {
      const positionalId = tryParseInt32(path)
      if (positionalId !== undefined) {
        instanceId = positionalId
        path = null
      }
    }

    await runWithConnection(ctx, async (connection) => {
      const response = await sendToUnity(ctx, connection, 'get_object', {
        scene_path: path,
        instance_id: instanceId,
        asset_path: assetPath,
        include_prefab_info: includePrefabInfo,
        include_prefab_overrides: includePrefabOverrides,
        children: includeChildren,
        props,
      })
      if (response === null) return
      printObjectInfo(ctx, response)
    })
  },
}

function printObjectInfo(ctx: RunContext, frame: string): void {
  if (emitRawJson(ctx, frame)) return
  if (processResponse(ctx, frame)) return

  try {
    const root = JsonElement.parse(frame)
    const result = root.get('result')
    if (result.kind !== 'object') {
      ctx.out(root.toString())
      return
    }

    // The object sits in "result.object", or result is the object itself
    const nested = result.get('object')
    if (nested.kind === 'object') {
      printObject(ctx, nested)
      printMissing(ctx, result)
    } else if (result.has('name')) {
      printObject(ctx, result)
      printMissing(ctx, result)
    } else if (result.has('error')) {
      writeError(ctx, extractErrorMessage(result.get('error')), 'unity')
    } else {
      ctx.out(root.toString())
    }
  } catch (error) {
    if (error instanceof ExitNow || !(error instanceof JsonSyntaxError)) throw error
    ctx.out(frame)
  }
}

/** The requested --props that no component has — information, not an error: the field may simply not exist. */
function printMissing(ctx: RunContext, result: JsonElement): void {
  const missing = result.get('missing')
  if (missing.kind !== 'array' || missing.length === 0) return
  ctx.out('')
  ctx.out(`missing (requested via --props but not found): ${missing.items().map((item) => item.readString() ?? '').join(', ')}`)
}

function printObject(ctx: RunContext, obj: JsonElement): void {
  const name = stringProperty(obj, 'name') ?? '?'
  const instanceId = intProperty(obj, 'instance_id')
  const assetPath = stringProperty(obj, 'asset_path')
  const assetGuid = stringProperty(obj, 'asset_guid')
  const assetType = stringProperty(obj, 'asset_type')

  ctx.out(`Name: ${name}`)
  ctx.out(`InstanceId: ${instanceId}`)
  if (isFilled(assetPath)) ctx.out(`Asset Path: ${assetPath}`)
  if (isFilled(assetGuid)) ctx.out(`Asset GUID: ${assetGuid}`)
  if (isFilled(assetType)) ctx.out(`Asset Type: ${assetType}`)

  if (assetType === 'scriptable_object') {
    printScriptableObject(ctx, obj)
    return
  }

  const path = stringProperty(obj, 'path') ?? '?'
  const active = boolProperty(obj, 'active')
  const activeSelf = boolProperty(obj, 'active_self')
  const tag = stringProperty(obj, 'tag') ?? 'Untagged'
  const layer = stringProperty(obj, 'layer') ?? '0'
  const childCount = intProperty(obj, 'childCount')

  ctx.out(`Path: ${path}`)
  ctx.out(`Active: ${csharpBool(active)} (self: ${csharpBool(activeSelf)})`)
  ctx.out(`Tag: ${tag}`)
  ctx.out(`Layer: ${layer}`)

  // get_object carries no subtree by design — say so when there is one, or an agent concludes there are no children
  const summary = obj.get('children_summary')
  if (summary.kind === 'object') {
    // --children: one page of navigation stubs (id / name / active / childCount / components)
    const total = intProperty(summary, 'total')
    ctx.out(`Children: ${total}`)
    const items = summary.get('items')
    if (items.kind === 'array') {
      for (const item of items.items()) {
        const childName = stringProperty(item, 'name') ?? '?'
        const childId = intProperty(item, 'id')
        const childActive = boolProperty(item, 'active')
        const childCount = intProperty(item, 'childCount')
        const componentList = item.get('components')
        const components = componentList.kind === 'array' ? componentList.items().map((component) => component.readString() ?? '').join(', ') : ''
        const status = childActive ? '' : ', inactive'
        const note = childCount > 0 ? `, ${childCount} children` : ''
        ctx.out(`  - ${childName} (id: ${childId}${status}${note}) [${components}]`)
      }
    }
    if (boolProperty(summary, 'truncated')) ctx.out(`  (+more children truncated — total ${total}, items capped at 100)`)
  } else if (childCount > 0 && obj.get('children_truncated').kind === 'true') {
    ctx.out(`Children: ${childCount} (not expanded here — use 'list_hierarchy "${path}" --depth=N' or --children to inspect)`)
  } else {
    ctx.out(`Children: ${childCount}`)
  }

  printPrefabInfo(ctx, obj)

  const components = obj.get('components')
  if (components.kind === 'array') {
    const names = components.items().map((component) => component.readString()).filter((component): component is string => isFilled(component))
    ctx.out(`Components: ${names.join(', ')}`)
  }

  const details = obj.get('componentDetails')
  if (details.kind === 'array') {
    ctx.out('\nComponent Details:')
    for (const detail of details.items()) {
      const type = stringProperty(detail, 'type') ?? '?'
      const enabled = nullableBoolProperty(detail, 'enabled')
      const props = stringProperty(detail, 'properties') ?? ''

      // A component without an enabled property (Transform) gets no state in its header
      const enabledText = enabled === true ? 'enabled' : enabled === false ? 'disabled' : ''
      ctx.out(enabledText === '' ? `  [${type}]` : `  [${type}] (${enabledText})`)

      if (props !== '') {
        // The field text has line breaks of its own; every continuation line is indented to line up under the header
        ctx.out(`    ${props.replaceAll('\n', '\n    ')}`)
      }

      // What belongs to no field (a RectTransform's layout source): set apart from the fields
      const note = stringProperty(detail, 'note')
      if (isFilled(note)) ctx.out(`    ── ${note}`)
    }
  }

  printScreenGeometry(ctx, obj)
}

/** Where the object is on screen: position, rectangle, the view it was computed for,
 * the camera — and above all the note, which says when the numbers are degraded. */
function printScreenGeometry(ctx: RunContext, obj: JsonElement): void {
  const pos = obj.get('screen_pos')
  const rect = obj.get('screen_rect')
  const size = obj.get('screen_size')
  const camera = obj.get('screen_camera')
  const hasPos = pos.kind === 'array'
  const hasRect = rect.kind === 'array'
  const hasSize = size.kind === 'array'
  const hasCamera = camera.kind === 'string'
  const note = stringProperty(obj, 'screen_geometry_note')
  if (!hasPos && !hasRect && !hasSize && !hasCamera && !isFilled(note)) return

  const num = (element: JsonElement): string => formatCustom(element.getDouble(), 0, 1)
  let parts = ''
  if (hasPos && pos.length >= 2) parts += `pos=(${num(pos.at(0))}, ${num(pos.at(1))})`
  if (hasRect && rect.length >= 4) parts += `${parts === '' ? '' : ' '}rect=[${num(rect.at(0))}, ${num(rect.at(1))}, ${num(rect.at(2))}, ${num(rect.at(3))}]`
  if (hasSize && size.length >= 2) parts += `${parts === '' ? '' : ' '}view=${num(size.at(0))}x${num(size.at(1))}`
  if (hasCamera) parts += `${parts === '' ? '' : ' '}camera=${camera.getString()}`
  if (parts !== '') ctx.out(`\nScreen: ${parts}`)
  if (isFilled(note)) ctx.out(`  Screen note: ${note}`)
}

function printPrefabInfo(ctx: RunContext, obj: JsonElement): void {
  if (obj.get('is_prefab_instance').kind !== 'true') return

  ctx.out('')
  ctx.out('Prefab Instance Info:')
  const prefabAssetPath = stringProperty(obj, 'prefab_asset_path')
  const prefabAssetType = stringProperty(obj, 'prefab_asset_type')
  const prefabStatus = stringProperty(obj, 'prefab_instance_status')
  const nearest = stringProperty(obj, 'nearest_prefab_instance_root')
  const outermost = stringProperty(obj, 'outermost_prefab_instance_root')

  if (isFilled(prefabAssetPath)) ctx.out(`  Asset Path: ${prefabAssetPath}`)
  if (isFilled(prefabAssetType)) ctx.out(`  Asset Type: ${prefabAssetType}`)
  if (isFilled(prefabStatus)) ctx.out(`  Instance Status: ${prefabStatus}`)
  if (isFilled(nearest)) ctx.out(`  Nearest Instance Root: ${nearest}`)
  if (isFilled(outermost)) ctx.out(`  Outermost Instance Root: ${outermost}`)

  // Nearest and outermost roots differ inside a nested prefab
  if (isFilled(nearest) && isFilled(outermost) && nearest !== outermost) ctx.out('  Nested Prefab: true')

  // The override summary (filled by include_prefab_info / include_prefab_overrides; override_scope_root marks it)
  const scopeRoot = stringProperty(obj, 'override_scope_root')
  if (!isFilled(scopeRoot)) return
  const hasOverrides = obj.get('has_overrides').kind === 'true'
  const addedComp = intProperty(obj, 'added_component_count')
  const removedComp = intProperty(obj, 'removed_component_count')
  const addedGo = intProperty(obj, 'added_gameobject_count')
  const objOverride = intProperty(obj, 'object_override_count')
  ctx.out(`  Has Overrides: ${csharpBool(hasOverrides)}`)
  ctx.out(`  Override Summary: modified=${objOverride}, added components=${addedComp}, removed components=${removedComp}, added objects=${addedGo}`)

  // Overrides are always computed against the OUTERMOST instance root (Unity's API insists):
  // for a nested instance they belong to the outer root, not to the nested instance itself
  const isNestedQuery = isFilled(nearest) && nearest !== scopeRoot
  if (isNestedQuery) {
    ctx.out(`  Override Scope Root: ${scopeRoot}`)
    ctx.out(`  (Note: overrides belong to the outer instance root ${scopeRoot}, not the nested instance ${nearest} itself; Unity API cannot query a nested instance's overrides relative to its immediate source)`)
  }

  printPrefabOverrideDetails(ctx, obj)
}

function printPrefabOverrideDetails(ctx: RunContext, obj: JsonElement): void {
  const list = (name: string, title: string, render: (entry: JsonElement) => string): void => {
    const entries = obj.get(name)
    if (entries.kind !== 'array' || entries.length === 0) return
    ctx.out(`  ${title}:`)
    for (const entry of entries.items()) ctx.out(`    ${render(entry)}`)
  }
  list('prefab_overrides', 'Modified Properties', (entry) => `[modified] ${stringProperty(entry, 'path') ?? '?'}`)
  list('prefab_added_components', 'Added Components', (entry) => `[added comp] ${stringProperty(entry, 'type') ?? '?'} (at ${stringProperty(entry, 'path') ?? '?'})`)
  list('prefab_removed_components', 'Removed Components', (entry) => `[removed comp] ${stringProperty(entry, 'type') ?? '?'} (at ${stringProperty(entry, 'path') ?? '?'})`)
  list('prefab_added_gameobjects', 'Added GameObjects', (entry) => `[added obj] ${stringProperty(entry, 'name') ?? '?'} (at ${stringProperty(entry, 'path') ?? '?'})`)
}

function printScriptableObject(ctx: RunContext, obj: JsonElement): void {
  const soType = stringProperty(obj, 'so_type')
  if (isFilled(soType)) ctx.out(`Script Type: ${soType}`)

  const fields = obj.get('serialized_fields')
  if (fields.kind === 'array') {
    ctx.out('\nSerialized Fields:')
    for (const field of fields.items()) {
      const fieldName = stringProperty(field, 'name') ?? '?'
      const fieldType = stringProperty(field, 'type') ?? '?'
      const fieldValue = stringProperty(field, 'value') ?? ''
      ctx.out(`  ${fieldName} (${fieldType}): ${fieldValue}`)
    }
  }
}

/** C# prints a boolean capitalized. */
function csharpBool(value: boolean): string {
  return value ? 'True' : 'False'
}
