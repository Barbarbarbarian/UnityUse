using System.Text.Json;
using UnityUse.Core.Models;

namespace UnityUse.Cli.Commands;

/// <summary>
/// get_object command - Get detailed info for a GameObject (scene object or Prefab)
/// </summary>
public class GetObjectCommand : UnityCommandBase
{
    public GetObjectCommand() : base(
        name: "get_object",
        alias: "go",
        description: "Get detailed info for a GameObject (scene object or Prefab)",
        usage: "get_object <path> [--id=N] [--asset=PATH] [--include-prefab-info] [--include-prefab-overrides] [--children] [--props=field1,field2]",
        detailDescription: @"Get detailed information for a GameObject.

Supports scene objects and Prefab assets. Returns the same GameObjectInfo structure for both.

Parameters:
- path: Scene object path (optional if --id or --asset is specified)
- --id: Unity InstanceId (optional)
- --asset: Prefab asset path (optional)
- --include-prefab-info: Fill prefab instance info (is_prefab_instance/prefab_asset_path/type/status/roots). Editor only.
- --include-prefab-overrides: Also expand prefab override details (implies --include-prefab-info). Editor only.
- --children: One-page child navigation stubs. Editor+Runtime.
- --props: Comma-separated field filter (2026-10, Editor only) — return only the requested
  fields (case-insensitive; entry keys match with their m_ prefix stripped, so
  localPosition matches m_LocalPosition), unmatched names land in the result's
  missing list. Verification probes that only need 2-3 fields (currentAngle, text)
  stop paying for the full dump.

Priority: --asset > --id > path

Examples:
- get_object Main Camera       # Get info for Main Camera object
- get_object FPS_Controller/MainCamera  # Get info for nested object
- get_object --id=12345        # Get info by InstanceId
- get_object --asset=Assets/Prefabs/Player.prefab  # Get Prefab info
- get_object Player --include-prefab-info  # Show prefab instance status
- get_object Player --include-prefab-overrides  # List prefab overrides
- get_object StateManager --children  # One-page child stubs (id/name/active/components)",
        validator: args => args.Length >= 1,
        action: ExecuteGetObject)
    {
    }

    private static void ExecuteGetObject(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--id", "--instance_id", "--asset", "--asset_path",
            "--include-prefab-info", "--include-prefab-overrides", "--children",
            "--props"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--include-prefab-info", "--include-prefab-overrides", "--children"
        };

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        string? path = positionals.Count > 0 ? positionals[0] : null;
        int? instanceId = null;
        string? assetPath = null;
        var includePrefabInfo = GetBoolFlag(flags, "--include-prefab-info");
        var includePrefabOverrides = GetBoolFlag(flags, "--include-prefab-overrides");
        var includeChildren = GetBoolFlag(flags, "--children");
        // --props=a,b,c / --props a,b,c：字段过滤（只返回请求字段，未命中进 missing 列表；Editor only）
        List<string>? propsList = null;
        var propsStr = GetFlag(flags, "--props");
        if (!string.IsNullOrWhiteSpace(propsStr))
        {
            propsList = propsStr.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (propsList.Count == 0) propsList = null;
        }
        // --include-prefab-overrides 隐含 --include-prefab-info
        if (includePrefabOverrides) includePrefabInfo = true;

        var idStr = GetFlag(flags, "--id", "--instance_id");
        if (!ParseIntFlag(idStr, "--id", ref instanceId)) return;

        assetPath = GetFlag(flags, "--asset", "--asset_path");

        // 位置参数是纯数字（含负号）时视为 InstanceId：get_object -14568 等价于 --id=-14568
        // （负 InstanceId 是 Unity 场景对象的常态；此前裸负数被解析成未知选项）
        if (instanceId == null && assetPath == null && path != null && int.TryParse(path, out var pid))
        {
            instanceId = pid;
            path = null;
        }

        ExecuteAsync(path, instanceId, assetPath, includePrefabInfo, includePrefabOverrides, includeChildren, propsList).Wait();
    }

    private static async Task ExecuteAsync(string? path, int? instanceId, string? assetPath, bool includePrefabInfo, bool includePrefabOverrides, bool includeChildren, List<string>? props)
    {
        await ExecuteWithConnectionAsync(async connection =>
        {
            var parameters = new GetObjectParameters
            {
                ScenePath = path,
                InstanceId = instanceId,
                AssetPath = assetPath,
                IncludePrefabInfo = includePrefabInfo,
                IncludePrefabOverrides = includePrefabOverrides,
                Children = includeChildren,
                Props = props
            };
            var response = await connection.SendCommandAsync("get_object", parameters);
            if (response == null)
            {
                WriteError("No response from Unity", "connection");
                return;
            }

            PrintObjectInfo(response);
        });
    }

    /// <summary>--props 过滤时提示未命中的请求字段（信息级，不是错误——字段可能本就不存在）。</summary>
    private static void PrintMissing(JsonElement result)
    {
        if (result.TryGetProperty("missing", out var missing) &&
            missing.ValueKind == JsonValueKind.Array &&
            missing.GetArrayLength() > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"missing (requested via --props but not found): " +
                              string.Join(", ", missing.EnumerateArray().Select(m => m.GetString())));
        }
    }

    private static void PrintObjectInfo(string jsonStr)
    {
        if (EmitRawJsonIfEnabled(jsonStr)) return;
        if (ProcessResponse(jsonStr)) return;

        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;

            // Get result object
            if (root.TryGetProperty("result", out var result) &&
                result.ValueKind == JsonValueKind.Object)
            {
                // Check if result has an "object" nested inside, or is the object itself
                if (result.TryGetProperty("object", out var nestedObj) &&
                    nestedObj.ValueKind == JsonValueKind.Object)
                {
                    PrintObject(nestedObj);
                    PrintMissing(result);
                }
                else if (result.TryGetProperty("name", out _))
                {
                    // result itself is the object (has "name" property)
                    PrintObject(result);
                    PrintMissing(result);
                }
                else if (result.TryGetProperty("error", out var errorElem2))
                {
                    WriteError(ExtractErrorMessage(errorElem2), "unity");
                }
                else
                {
                    Console.WriteLine(doc.RootElement.ToString());
                }
            }
            else
            {
                Console.WriteLine(doc.RootElement.ToString());
            }
        }
        catch (JsonException)
        {
            Console.WriteLine(jsonStr);
        }
    }

    /// <summary>
    /// 从 JSON error 元素提取消息（兼容 String 和 Object 两种结构）
    /// </summary>
    private static void PrintObject(JsonElement obj)
    {
        var name = GetStringProperty(obj, "name") ?? "?";
        var instanceId = GetIntProperty(obj, "instance_id");
        var assetPath = GetStringProperty(obj, "asset_path");
        var assetGuid = GetStringProperty(obj, "asset_guid");
        var assetType = GetStringProperty(obj, "asset_type");

        Console.WriteLine($"Name: {name}");
        Console.WriteLine($"InstanceId: {instanceId}");
        if (!string.IsNullOrEmpty(assetPath))
            Console.WriteLine($"Asset Path: {assetPath}");
        if (!string.IsNullOrEmpty(assetGuid))
            Console.WriteLine($"Asset GUID: {assetGuid}");
        if (!string.IsNullOrEmpty(assetType))
            Console.WriteLine($"Asset Type: {assetType}");

        if (assetType == "scriptable_object")
        {
            PrintScriptableObject(obj);
            return;
        }

        // GameObject 专属字段
        var path = GetStringProperty(obj, "path") ?? "?";
        var active = GetBoolProperty(obj, "active");
        var activeSelf = GetBoolProperty(obj, "active_self");
        var tag = GetStringProperty(obj, "tag") ?? "Untagged";
        var layer = GetStringProperty(obj, "layer") ?? "0";
        var childCount = GetIntProperty(obj, "childCount");

        Console.WriteLine($"Path: {path}");
        Console.WriteLine($"Active: {active} (self: {activeSelf})");
        Console.WriteLine($"Tag: {tag}");
        Console.WriteLine($"Layer: {layer}");
        // get_object 按设计不含子树；有子物体时提示用 list_hierarchy 下钻，避免 agent 误以为没有子物体
        if (obj.TryGetProperty("children_summary", out var summaryElem) && summaryElem.ValueKind == JsonValueKind.Object)
        {
            // --children：一页导航 stub（id/name/active/childCount/components）
            var total = GetIntProperty(summaryElem, "total");
            Console.WriteLine($"Children: {total}");
            if (summaryElem.TryGetProperty("items", out var itemsElem) && itemsElem.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in itemsElem.EnumerateArray())
                {
                    var cname = GetStringProperty(item, "name") ?? "?";
                    var cid = GetIntProperty(item, "id");
                    var cactive = GetBoolProperty(item, "active");
                    var ccount = GetIntProperty(item, "childCount");
                    var comps = item.TryGetProperty("components", out var compsElem) && compsElem.ValueKind == JsonValueKind.Array
                        ? string.Join(", ", compsElem.EnumerateArray().Select(c => c.GetString()))
                        : "";
                    var status = cactive ? "" : ", inactive";
                    var childNote = ccount > 0 ? $", {ccount} children" : "";
                    Console.WriteLine($"  - {cname} (id: {cid}{status}{childNote}) [{comps}]");
                }
            }
            if (GetBoolProperty(summaryElem, "truncated"))
                Console.WriteLine($"  (+more children truncated — total {total}, items capped at 100)");
        }
        else if (childCount > 0 && obj.TryGetProperty("children_truncated", out var truncProp)
                           && truncProp.ValueKind == JsonValueKind.True)
            Console.WriteLine($"Children: {childCount} (not expanded here — use 'list_hierarchy \"{path}\" --depth=N' or --children to inspect)");
        else
            Console.WriteLine($"Children: {childCount}");

        // Prefab 实例信息（Editor only，include_prefab_info=true 时才有）
        PrintPrefabInfo(obj);

        // Components
        if (obj.TryGetProperty("components", out var components) &&
            components.ValueKind == JsonValueKind.Array)
        {
            var compList = components.EnumerateArray()
                .Select(c => c.GetString())
                .Where(c => !string.IsNullOrEmpty(c))
                .ToList();
            Console.WriteLine($"Components: {string.Join(", ", compList)}");
        }

        // Component details
        if (obj.TryGetProperty("componentDetails", out var details) &&
            details.ValueKind == JsonValueKind.Array)
        {
            Console.WriteLine("\nComponent Details:");
            foreach (var detail in details.EnumerateArray())
            {
                var type = GetStringProperty(detail, "type") ?? "?";
                var enabled = GetNullableBoolProperty(detail, "enabled");
                var props = GetStringProperty(detail, "properties") ?? "";

                var enabledStr = enabled switch
                {
                    true => "enabled",
                    false => "disabled",
                    null => ""  // 组件没有 enabled 属性
                };

                var header = string.IsNullOrEmpty(enabledStr)
                    ? $"  [{type}]"
                    : $"  [{type}] ({enabledStr})";
                Console.WriteLine(header);

                if (!string.IsNullOrEmpty(props))
                {
                    // props may contain embedded newlines (either from the
                    // ≥3-fields-per-line rule in the printers, or from the
                    // multi-driver layout_source block). Re-indent every
                    // continuation line so all field/driver rows align under
                    // the [Component] header.
                    var indented = props.Replace("\n", "\n    ");
                    Console.WriteLine($"    {indented}");
                }

                // 组件级注记（2026-10-09 假字段清理）：layout_source 等不属于任何字段的诊断，
                // 从 properties 文本移到 detail.note；── 前缀保持"非字段"视觉
                var compNote = GetStringProperty(detail, "note");
                if (!string.IsNullOrEmpty(compNote))
                    Console.WriteLine($"    ── {compNote}");
            }
        }

        // 屏幕几何段（2026-10-09 可见性修复）：字段此前只在 --json 里存在，文本输出完全不渲染，
        // agent 视为能力不存在。字段缺省（未计算/静默跳过）则整段不输出——与 --json 的省略语义一致
        PrintScreenGeometry(obj);
    }

    /// <summary>
    /// 渲染屏幕几何字段：screen_pos/screen_rect/screen_size/screen_camera 一行简表 +
    /// screen_geometry_note 单独一行（警告性质，最重要——edit-mode 降级/截断聚合等）。
    /// 坐标语义：像素，左下原点；rect=[x,y,w,h]。screen_camera 仅 3D 路径有（Camera.main 名）。
    /// </summary>
    private static void PrintScreenGeometry(JsonElement obj)
    {
        var hasPos = obj.TryGetProperty("screen_pos", out var posElem) && posElem.ValueKind == JsonValueKind.Array;
        var hasRect = obj.TryGetProperty("screen_rect", out var rectElem) && rectElem.ValueKind == JsonValueKind.Array;
        var hasSize = obj.TryGetProperty("screen_size", out var sizeElem) && sizeElem.ValueKind == JsonValueKind.Array;
        var hasCamera = obj.TryGetProperty("screen_camera", out var camElem) && camElem.ValueKind == JsonValueKind.String;
        var note = GetStringProperty(obj, "screen_geometry_note");
        if (!hasPos && !hasRect && !hasSize && !hasCamera && string.IsNullOrEmpty(note)) return;

        static string Num(JsonElement e) => e.GetDouble().ToString("0.#");
        string? parts = null;
        if (hasPos && posElem.GetArrayLength() >= 2)
            parts += $"pos=({Num(posElem[0])}, {Num(posElem[1])})";
        if (hasRect && rectElem.GetArrayLength() >= 4)
            parts += (parts != null ? " " : "") + $"rect=[{Num(rectElem[0])}, {Num(rectElem[1])}, {Num(rectElem[2])}, {Num(rectElem[3])}]";
        if (hasSize && sizeElem.GetArrayLength() >= 2)
            parts += (parts != null ? " " : "") + $"view={Num(sizeElem[0])}x{Num(sizeElem[1])}";
        if (hasCamera)
            parts += (parts != null ? " " : "") + $"camera={camElem.GetString()}";
        if (parts != null)
            Console.WriteLine($"\nScreen: {parts}");
        if (!string.IsNullOrEmpty(note))
            Console.WriteLine($"  Screen note: {note}");
    }

    /// <summary>
    /// 打印 prefab 实例信息（is_prefab_instance / asset_path / type / status / roots / override 摘要 + 详情）。
    /// 仅当 JSON 含 is_prefab_instance 字段时输出。
    /// </summary>
    private static void PrintPrefabInfo(JsonElement obj)
    {
        if (!obj.TryGetProperty("is_prefab_instance", out var isInstProp)) return;
        var isPrefabInstance = isInstProp.ValueKind == JsonValueKind.True;
        if (!isPrefabInstance) return;

        Console.WriteLine();
        Console.WriteLine("Prefab Instance Info:");
        var prefabAssetPath = GetStringProperty(obj, "prefab_asset_path");
        var prefabAssetType = GetStringProperty(obj, "prefab_asset_type");
        var prefabStatus = GetStringProperty(obj, "prefab_instance_status");
        var nearest = GetStringProperty(obj, "nearest_prefab_instance_root");
        var outermost = GetStringProperty(obj, "outermost_prefab_instance_root");

        if (!string.IsNullOrEmpty(prefabAssetPath))
            Console.WriteLine($"  Asset Path: {prefabAssetPath}");
        if (!string.IsNullOrEmpty(prefabAssetType))
            Console.WriteLine($"  Asset Type: {prefabAssetType}");
        if (!string.IsNullOrEmpty(prefabStatus))
            Console.WriteLine($"  Instance Status: {prefabStatus}");
        if (!string.IsNullOrEmpty(nearest))
            Console.WriteLine($"  Nearest Instance Root: {nearest}");
        if (!string.IsNullOrEmpty(outermost))
            Console.WriteLine($"  Outermost Instance Root: {outermost}");

        // 嵌套 prefab 判断
        if (!string.IsNullOrEmpty(nearest) && !string.IsNullOrEmpty(outermost)
            && nearest != outermost)
        {
            Console.WriteLine($"  Nested Prefab: true");
        }

        // Override 摘要（include_prefab_info 或 include_prefab_overrides 时填充，由 override_scope_root 标识）
        var scopeRoot = GetStringProperty(obj, "override_scope_root");
        if (!string.IsNullOrEmpty(scopeRoot))
        {
            var hasOverrides = obj.TryGetProperty("has_overrides", out var hasOvProp) && hasOvProp.ValueKind == JsonValueKind.True;
            var addedComp = GetIntProperty(obj, "added_component_count");
            var removedComp = GetIntProperty(obj, "removed_component_count");
            var addedGo = GetIntProperty(obj, "added_gameobject_count");
            var objOv = GetIntProperty(obj, "object_override_count");
            Console.WriteLine($"  Has Overrides: {hasOverrides}");
            Console.WriteLine($"  Override Summary: modified={objOv}, added components={addedComp}, removed components={removedComp}, added objects={addedGo}");

            // 归属层级标注：override 总是基于【最外层实例根】计算（Unity API 强制）。
            // 查询嵌套实例时，scopeRoot != nearest 说明 override 属于外层实例，非该嵌套实例自身。
            var isNestedQuery = !string.IsNullOrEmpty(nearest) && nearest != scopeRoot;
            if (isNestedQuery)
            {
                Console.WriteLine($"  Override Scope Root: {scopeRoot}");
                Console.WriteLine($"  (Note: overrides belong to the outer instance root {scopeRoot}, not the nested instance {nearest} itself; Unity API cannot query a nested instance's overrides relative to its immediate source)");
            }

            PrintPrefabOverrideDetails(obj);
        }
    }

    /// <summary>
    /// 打印 prefab override 的详情列表（object overrides / added components / removed components / added gameobjects）。
    /// </summary>
    private static void PrintPrefabOverrideDetails(JsonElement obj)
    {
        if (obj.TryGetProperty("prefab_overrides", out var objOvs) && objOvs.ValueKind == JsonValueKind.Array && objOvs.GetArrayLength() > 0)
        {
            Console.WriteLine("  Modified Properties:");
            foreach (var ov in objOvs.EnumerateArray())
            {
                var p = GetStringProperty(ov, "path") ?? "?";
                Console.WriteLine($"    [modified] {p}");
            }
        }

        if (obj.TryGetProperty("prefab_added_components", out var addedComps) && addedComps.ValueKind == JsonValueKind.Array && addedComps.GetArrayLength() > 0)
        {
            Console.WriteLine("  Added Components:");
            foreach (var ac in addedComps.EnumerateArray())
            {
                var p = GetStringProperty(ac, "path") ?? "?";
                var t = GetStringProperty(ac, "type") ?? "?";
                Console.WriteLine($"    [added comp] {t} (at {p})");
            }
        }

        if (obj.TryGetProperty("prefab_removed_components", out var removedComps) && removedComps.ValueKind == JsonValueKind.Array && removedComps.GetArrayLength() > 0)
        {
            Console.WriteLine("  Removed Components:");
            foreach (var rc in removedComps.EnumerateArray())
            {
                var p = GetStringProperty(rc, "path") ?? "?";
                var t = GetStringProperty(rc, "type") ?? "?";
                Console.WriteLine($"    [removed comp] {t} (at {p})");
            }
        }

        if (obj.TryGetProperty("prefab_added_gameobjects", out var addedGos) && addedGos.ValueKind == JsonValueKind.Array && addedGos.GetArrayLength() > 0)
        {
            Console.WriteLine("  Added GameObjects:");
            foreach (var ag in addedGos.EnumerateArray())
            {
                var p = GetStringProperty(ag, "path") ?? "?";
                var n = GetStringProperty(ag, "name") ?? "?";
                Console.WriteLine($"    [added obj] {n} (at {p})");
            }
        }
    }

    private static void PrintScriptableObject(JsonElement obj)
    {
        var soType = GetStringProperty(obj, "so_type");
        if (!string.IsNullOrEmpty(soType))
            Console.WriteLine($"Script Type: {soType}");

        if (obj.TryGetProperty("serialized_fields", out var fields) &&
            fields.ValueKind == JsonValueKind.Array)
        {
            Console.WriteLine("\nSerialized Fields:");
            foreach (var field in fields.EnumerateArray())
            {
                var fieldName = GetStringProperty(field, "name") ?? "?";
                var fieldType = GetStringProperty(field, "type") ?? "?";
                var fieldValue = GetStringProperty(field, "value") ?? "";
                Console.WriteLine($"  {fieldName} ({fieldType}): {fieldValue}");
            }
        }
    }
    
}
