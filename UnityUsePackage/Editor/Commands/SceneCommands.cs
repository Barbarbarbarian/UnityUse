#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using UnityEditor;
using UnityEditor.Compilation;
using UnityUse.Runtime.Models;
using UnityUse.Runtime.Utils;
using UnityUse.Runtime.Tasks;
using UnityUse.Editor.Utils;

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// 场景命令处理器
    /// </summary>
    internal static class SceneCommands
    {
        internal const string KindRefreshAssets = "refresh_assets";
        internal const string MarkerRefreshTriggered = "refresh_assets triggered";
        internal static bool? PlayModeOverrideForTest;

        // refresh_assets 的执行器登记到 PendingActionQueue（域重载后按 rerun 策略恢复）。
        // 不能用 EditorApplication.delayCall：它依赖 Inspector 更新，窗口失焦时可能不触发（薛定谔 bug）。
        // update 是主循环 tick，即使窗口在后台也持续触发，更可靠。
        // 用 [InitializeOnLoadMethod] 而非静态构造注册：保证首次 update Tick 前执行器必然就绪。
        [InitializeOnLoadMethod]
        private static void RegisterPendingExecutor()
        {
            PendingActionQueue.RegisterExecutor(KindRefreshAssets, ExecuteRefresh);
        }

        /// <summary>执行入口保持由 SceneCommands 注册，跨帧状态机由 RefreshTaskCoordinator 维护。</summary>
        private static bool ExecuteRefresh(PendingActionQueue.PendingIntent intent) =>
            RefreshTaskCoordinator.Execute(intent);

        /// <summary>
        /// 列举场景层级
        /// </summary>
        public static HierarchyListResult ListHierarchy(string? parametersJson)
        {
            var path = "/";
            var depth = 1;
            var includeInactive = true;
            var scriptsOnly = false;
            var includePrefabInfo = false;
            int? instanceId = null;
            LhParams? parsed = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                parsed = JsonConvert.DeserializeObject<LhParams>(parametersJson!);
                if (parsed != null)
                {
                    if (!string.IsNullOrEmpty(parsed.path)) path = parsed.path;
                    if (parsed.instance_id.HasValue && parsed.instance_id.Value != 0) instanceId = parsed.instance_id;
                    // depth 语义：负数 = 不限制递归（-1 表示完整层级），0 = 仅根节点自身，正数 = 递归层数
                    depth = parsed.depth < 0 ? int.MaxValue : parsed.depth;
                    includeInactive = parsed.include_inactive;
                    scriptsOnly = parsed.scripts_only;
                    includePrefabInfo = parsed.include_prefab_info;
                }
            }

            var result = new HierarchyListResult { path = path };

            // asset_path 分支：加载 Prefab 并列举其子物体层级
            if (!string.IsNullOrEmpty(parsed?.asset_path))
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(parsed!.asset_path);
                if (asset == null)
                    throw new Exception($"Asset not found at path: {parsed.asset_path}");
                if (asset is not GameObject prefabGo)
                    throw new Exception($"Not a Prefab (GameObject): {asset.GetType().Name}. asset_path only supports Prefab.");
                var rootInfo = SceneHierarchy.BuildTree(prefabGo, 0, true, scriptsOnly);
                if (rootInfo != null)
                    result.children = new List<GameObjectInfo> { rootInfo };
                return result;
            }

            // instance_id 分支：通过 InstanceId 解析物体
            if (instanceId.HasValue)
            {
                var obj = EditorUtility.InstanceIDToObject(instanceId.Value);
                if (obj == null)
                    throw new Exception($"Object not found with instance_id: {instanceId.Value}");
                if (obj is not GameObject go)
                    throw new Exception($"Not a GameObject: {obj.GetType().Name}");
                result.path = ScenePathUtil.GetPath(go);
                var rootInfo = SceneHierarchy.BuildTree(go, depth, includeInactive, scriptsOnly);
                result.children = rootInfo != null ? new List<GameObjectInfo> { rootInfo } : new List<GameObjectInfo>();
                if (includePrefabInfo) ApplyPrefabInfoToTree(result.children, false);
                return result;
            }

            // scene:Name 不带相对路径 = 浏览该场景的根列表（含 DontDestroyOnLoad 保留名）
            if (SceneAddress.TryParseSceneQualified(path!, out var sceneName, out var sceneRel) && sceneRel.Length == 0)
            {
                var roots = new List<GameObject>();
                if (!SceneAddress.TryCollectSceneRoots(sceneName, roots))
                    throw new Exception($"Scene not found: '{sceneName}' (loaded scenes + DontDestroyOnLoad are addressable)");

                foreach (var root in roots)
                {
                    if (!includeInactive && !root.activeInHierarchy) continue;
                    var rootInfo = SceneHierarchy.BuildTree(root, depth, includeInactive, scriptsOnly);
                    if (rootInfo != null) result.children.Add(rootInfo);
                }
            }
            else if (path == "/")
            {
                result.children = SceneHierarchy.ListRootObjects(depth, includeInactive, scriptsOnly);
            }
            else
            {
                var obj = ScenePathUtil.GetGameObject(path!);
                if (obj == null)
                    throw new Exception($"Object not found at path: {path}");

                var rootInfo = SceneHierarchy.BuildTree(obj, depth, includeInactive, scriptsOnly);
                result.children = rootInfo != null ? new List<GameObjectInfo> { rootInfo } : new List<GameObjectInfo>();
            }

            // Editor 端后处理：遍历结果树填充 prefab 基础信息（override 详情交给 get_object，避免大场景开销）
            if (includePrefabInfo) ApplyPrefabInfoToTree(result.children, false);

            return result;
        }

        /// <summary>
        /// 遍历层级树，按 instance_id 反查 GameObject 并填充 prefab 基础信息。
        /// includeOverrides 通常传 false（lh 不展开 override 详情，交给 get_object）。
        /// </summary>
        private static void ApplyPrefabInfoToTree(List<GameObjectInfo>? children, bool includeOverrides)
        {
            if (children == null) return;
            foreach (var node in children)
            {
                var go = EditorUtility.InstanceIDToObject(node.instance_id) as GameObject;
                if (go != null)
                {
                    PrefabInfoHelper.FillPrefabInfo(node, go, includeOverrides);
                }
                if (node.children != null) ApplyPrefabInfoToTree(node.children, includeOverrides);
            }
        }

        /// <summary>
        /// 获取物体详情（支持场景物体、Prefab、ScriptableObject 资产）
        /// </summary>
        public static AssetInfo GetObject(string? parametersJson)
        {
            if (string.IsNullOrEmpty(parametersJson))
            {
                throw new Exception("scene_path, instance_id, or asset_path is required");
            }

            var parsed = JsonConvert.DeserializeObject<GetObjParams>(parametersJson!);
            if (parsed == null)
            {
                throw new Exception("Invalid parameters");
            }

            // 优先级：asset_path > instance_id > scene_path
            var includePrefabInfo = parsed.include_prefab_info;
            var includePrefabOverrides = parsed.include_prefab_overrides;
            var includeChildren = parsed.children;
            var props = parsed.props is { Count: > 0 } ? parsed.props : null;

            if (!string.IsNullOrEmpty(parsed!.asset_path))
                return GetObjectByAssetPath(parsed.asset_path!, includePrefabInfo, includePrefabOverrides, includeChildren, props);

            if (parsed.instance_id.HasValue && parsed.instance_id.Value != 0)
            {
                var obj = EditorUtility.InstanceIDToObject(parsed.instance_id.Value);
                if (obj == null)
                    throw new Exception($"Object not found with instance_id: {parsed.instance_id.Value}");
                if (obj is not GameObject go)
                    throw new Exception($"Not a GameObject: {obj.GetType().Name}");
                return GetObjectDetail(go, includePrefabInfo, includePrefabOverrides, includeChildren, props);
            }

            if (!string.IsNullOrEmpty(parsed.scene_path))
            {
                var obj = ScenePathUtil.GetGameObject(parsed.scene_path);
                if (obj == null)
                    throw new Exception($"Object not found at path: {parsed.scene_path}");
                return GetObjectDetail(obj, includePrefabInfo, includePrefabOverrides, includeChildren, props);
            }

            // Round-3 P3：JsonConvert 静默丢未知键——agent 最自然的错键 path 落进这条泛化报错，
            // 检查原始 JSON 键给 did-you-mean（inform, never act：只指路不代猜）
            throw new Exception("scene_path, instance_id, or asset_path is required" +
                UnityUse.Runtime.Utils.FuzzyHint.LocatorKeyHint(parametersJson));
        }

        /// <summary>
        /// 通过资产路径加载资产并返回详情（支持 Prefab 和 ScriptableObject）
        /// </summary>
        private static AssetInfo GetObjectByAssetPath(string assetPath, bool includePrefabInfo, bool includePrefabOverrides, bool includeChildren = false, List<string>? props = null)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (asset == null)
                throw new Exception($"Asset not found at path: {assetPath}");

            if (asset is GameObject go)
            {
                var info = GetObjectDetail(go, includePrefabInfo, includePrefabOverrides, includeChildren, props);
                info.asset_path = assetPath;
                info.asset_guid = AssetDatabase.AssetPathToGUID(assetPath);
                info.asset_type = "prefab";
                return info;
            }

            if (asset is ScriptableObject so)
            {
                return GetScriptableObjectDetail(so, assetPath);
            }

            throw new Exception($"Unsupported asset type: {asset.GetType().Name}. Only Prefab (GameObject) and ScriptableObject (.asset) are supported.");
        }

        /// <summary>
        /// 搜索场景物体
        /// </summary>
        public static FindResult FindObjects(string? parametersJson)
        {
            var query = "";
            var useRegex = false;
            string? typeFilter = null;
            var includeInactive = true;
            var maxResults = 100;
            string? rootPath = null;
            int? rootInstanceId = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                var parsed = JsonConvert.DeserializeObject<FindParams>(parametersJson!);
                if (parsed != null)
                {
                    query = parsed.query ?? "";
                    useRegex = parsed.use_regex;
                    typeFilter = parsed.type;
                    includeInactive = parsed.include_inactive;
                    maxResults = parsed.max_results;
                    rootPath = parsed.path;
                    rootInstanceId = parsed.instance_id;
                }
            }

            // 至少需要 query 或 type 其中之一
            if (string.IsNullOrEmpty(query) && string.IsNullOrEmpty(typeFilter))
            {
                throw new Exception("query or type is required");
            }

            // 解析类型过滤器
            System.Type? componentType = null;
            if (!string.IsNullOrEmpty(typeFilter))
            {
                componentType = SceneSearch.FindComponentType(typeFilter!);
                if (componentType == null)
                {
                    throw new Exception($"Type not found: {typeFilter}");
                }
            }

            // 预编译正则表达式
            System.Text.RegularExpressions.Regex? regex = null;
            if (useRegex && !string.IsNullOrEmpty(query))
            {
                try
                {
                    regex = new System.Text.RegularExpressions.Regex(query, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                }
                catch (ArgumentException ex)
                {
                    throw new Exception($"Invalid regex pattern: {ex.Message}");
                }
            }

            var results = new List<GameObjectInfo>();
            var count = 0;

            // 确定搜索根节点（instance_id 优先于 path）
            GameObject? rootObj = null;
            if (rootInstanceId.HasValue && rootInstanceId.Value != 0)
            {
                rootObj = ScenePathUtil.GetGameObjectById(rootInstanceId.Value);
                if (rootObj == null)
                {
                    throw new Exception($"Object not found with instance_id: {rootInstanceId.Value}");
                }
            }
            else if (!string.IsNullOrEmpty(rootPath))
            {
                rootObj = ScenePathUtil.GetGameObject(rootPath!);
                if (rootObj == null)
                {
                    throw new Exception($"Object not found at path: {rootPath}");
                }
            }

            if (rootObj != null)
            {
                SceneSearch.SearchRecursive(rootObj, query, regex, componentType, includeInactive, maxResults, results, ref count);
            }
            else
            {
                // 搜索所有已加载场景
                for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                {
                    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (!scene.isLoaded) continue;

                    foreach (var root in scene.GetRootGameObjects())
                    {
                        SceneSearch.SearchRecursive(root, query, regex, componentType, includeInactive, maxResults, results, ref count);
                        if (count >= maxResults) break;
                    }
                    if (count >= maxResults) break;
                }

                // DontDestroyOnLoad 场景不在 SceneManager 场景列表中，单独枚举（播放态有内容）
                if (count < maxResults)
                {
                    var ddolRoots = new List<GameObject>();
                    SceneAddress.CollectDontDestroyOnLoadRoots(ddolRoots);
                    foreach (var root in ddolRoots)
                    {
                        SceneSearch.SearchRecursive(root, query, regex, componentType, includeInactive, maxResults, results, ref count);
                        if (count >= maxResults) break;
                    }
                }
            }

            return new FindResult { query = query, results = results, count = results.Count, truncated = results.Count >= maxResults };
        }



        /// <summary>
        /// 获取物体的详细信息（包含组件属性）
        /// </summary>
        private static GameObjectInfo GetObjectDetail(GameObject obj, bool includePrefabInfo = false, bool includePrefabOverrides = false, bool includeChildren = false, List<string>? props = null)
        {
            var info = new GameObjectInfo
            {
                instance_id = obj.GetInstanceID(),
                name = obj.name,
                path = ScenePathUtil.GetPath(obj),
                scene = obj.scene.IsValid() ? obj.scene.name : "",
                active = obj.activeInHierarchy,
                active_self = obj.activeSelf,
                childCount = obj.transform.childCount,
                tag = obj.tag,
                layer = GameObjectInfo.FormatLayer(obj.layer)
            };

            // get_object 按设计不返回子树；childCount>0 时置位，与 list_hierarchy 的 depth 截断
            // 共用同一约定（"有子物体但未展开"），消费者不必依赖 children 缺席的隐式推断。
            // children=true 时改为填充 children_summary 导航摘要，此时不再置截断标记
            if (includeChildren && obj.transform.childCount > 0)
                FillChildrenSummary(info, obj);
            else
                info.children_truncated = obj.transform.childCount > 0;

            // 屏幕几何计算字段（附属信息，失败只写 screen_geometry_note 不影响 get_object 成败）
            UiScreenGeom.FillScreenGeometry(info, obj);

            // props 过滤（2026-10）：跨组件收集命中名，最后算 missing（请求序）
            var propFilter = props is { Count: > 0 } ? props : null;
            var matchedProps = propFilter != null ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;

            foreach (var comp in obj.GetComponents<Component>())
            {
                if (comp == null)
                {
                    info.components.Add("Missing Script");
                    continue;
                }

                var typeName = comp.GetType().Name;
                info.components.Add(typeName);

                // 获取组件属性（过滤模式下跳过全量文本拼装——命中条目重建，见下）
                var properties = propFilter != null ? "" : ComponentPropertyPrinter.GetComponentProperties(comp);
                var entries = ComponentPropertyPrinter.GetComponentPropertyEntries(comp);

                // 字段过滤：按名精确匹配（忽略大小写；key 去 m_ 前缀后比较——m_LocalPosition
                // 匹配请求 localPosition/LocalPosition）；_truncated/_error 元条目始终保留
                //（携带集合状态）。文本形态 properties 由命中条目重建，保持 text/json 一致。
                if (propFilter != null)
                {
                    var kept = new List<PropertyEntry>();
                    foreach (var entry in entries)
                    {
                        if (entry.key.StartsWith("_"))
                        {
                            kept.Add(entry);
                            continue;
                        }
                        var normalized = entry.key.StartsWith("m_") ? entry.key.Substring(2) : entry.key;
                        if (propFilter.Any(p => string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase) ||
                                                 string.Equals(p, entry.key, StringComparison.OrdinalIgnoreCase)))
                        {
                            kept.Add(entry);
                            matchedProps!.Add(normalized);
                            matchedProps.Add(entry.key);
                        }
                    }
                    entries = kept;
                    // 重建文本：命中条目的 key = display；带注记的条目（m_LocalRotation 的 euler）
                    // 追加注记行——请求真字段即获得派生信息，无需知道任何派生键名
                    properties = kept.Count == 0
                        ? "(no requested fields on this component)"
                        : string.Join("\n", kept
                            .Where(e => !e.key.StartsWith("_"))
                            .Select(e => e.note != null ? $"{e.key} = {e.display}\n  ── {e.note}" : $"{e.key} = {e.display}"));
                }

                // 获取组件 enabled 状态（Behaviour 有 enabled 属性）
                bool? enabled = null;
                if (comp is Behaviour behaviour)
                {
                    enabled = behaviour.enabled;
                }

                info.componentDetails.Add(new ComponentDetail
                {
                    type = typeName,
                    enabled = enabled,
                    properties = properties ?? string.Empty,
                    property_entries = entries,
                    // 组件级注记（layout_source 等）：不属于任何字段的诊断，与字段列表契约分离
                    note = ComponentPropertyPrinter.GetComponentNote(comp)
                });
            }

            // 未命中的请求字段（按请求顺序）——提示 agent 字段名可能拼错或不在该物体上；
            // 只在有未命中时赋值（空列表没有信息量，序列化也省一个字段）。
            // 含 '.' 的条目追加原因（D17b，2026-10-30 评测）：点路径不支持≠字段不存在——
            // 此前 missing 的 "not found" 措辞会让 agent 得出字段不存在的错误结论
            if (propFilter != null)
            {
                var unmatched = propFilter.Where(p => !matchedProps!.Contains(p)).ToList();
                if (unmatched.Count > 0)
                {
                    info.missing = unmatched
                        .Select(p => p.IndexOf('.') >= 0
                            ? p + " (dotted paths are not supported — request the TOP-LEVEL field " +
                              "(the part before the first dot) and read the nested value from its display)"
                            : p)
                        .ToList();
                }
            }

            // Prefab 实例信息（Editor only，include_prefab_info=true 时填充）
            if (includePrefabInfo)
            {
                PrefabInfoHelper.FillPrefabInfo(info, obj, includePrefabOverrides);
            }

            return info;
        }

        /// <summary>children 摘要的 items 上限——超限置 truncated 并保留真实 total。</summary>
        private const int MaxChildStubs = 100;

        /// <summary>
        /// 填充子物体导航摘要（get_object children=true）：一页 stub（id/name/active/childCount/components），
        /// 让调用方一次拿到下钻句柄，不必对每个子物体再发一次查询。
        /// </summary>
        private static void FillChildrenSummary(GameObjectInfo info, GameObject obj)
        {
            var summary = new ChildrenSummary { total = obj.transform.childCount };
            foreach (Transform child in obj.transform)
            {
                if (summary.items.Count >= MaxChildStubs)
                {
                    summary.truncated = true;
                    break;
                }

                var childGo = child.gameObject;
                summary.items.Add(new ChildObjectStub
                {
                    id = childGo.GetInstanceID(),
                    name = childGo.name,
                    active = childGo.activeInHierarchy,
                    childCount = child.childCount,
                    components = childGo.GetComponents<Component>()
                        .Where(c => c != null)
                        .Select(c => c.GetType().Name)
                        .ToList()
                });
            }
            info.children_summary = summary;
        }

        /// <summary>
        /// 获取 ScriptableObject 资产的详细信息
        /// </summary>
        private static ScriptableObjectInfo GetScriptableObjectDetail(ScriptableObject so, string assetPath)
        {
            var info = new ScriptableObjectInfo
            {
                instance_id = so.GetInstanceID(),
                name = so.name,
                so_type = so.GetType().FullName,
                asset_path = assetPath,
                asset_guid = AssetDatabase.AssetPathToGUID(assetPath),
                asset_type = "scriptable_object"
            };

            // 用 SerializedObject 遍历序列化字段
            using var serializedObject = new SerializedObject(so);
            var prop = serializedObject.GetIterator();

            if (prop.NextVisible(true))
            {
                var count = 0;
                const int maxFields = 50;

                do
                {
                    if (ShouldSkipField(prop)) continue;

                    info.serialized_fields.Add(new SoField
                    {
                        name = prop.name,
                        type = GetFieldTypeString(prop, so),
                        value = GetFieldValueString(prop)
                    });

                    count++;
                    if (count >= maxFields) break;
                }
                while (prop.NextVisible(false));
            }

            return info;
        }

        /// <summary>
        /// 判断是否跳过 ScriptableObject 的某个序列化字段
        /// </summary>
        private static bool ShouldSkipField(SerializedProperty prop)
        {
            var name = prop.name;
            if (name == "m_Script" || name == "script") return true;
            if (name.StartsWith("m_Editor")) return true;
            return false;
        }

        /// <summary>
        /// 获取序列化字段的类型字符串（对数组/列表使用反射获取元素类型）
        /// </summary>
        private static string GetFieldTypeString(SerializedProperty prop, ScriptableObject so)
        {
            if (prop.isArray)
            {
                // 用反射从目标 ScriptableObject 获取真实 C# 字段/属性类型
                var memberType = GetMemberType(so.GetType(), prop.name);
                if (memberType != null)
                {
                    return CSharpTypeName(memberType);
                }
                return "List";
            }
            return prop.type;
        }

        private static System.Type? GetMemberType(System.Type ownerType, string name)
        {
            var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var field = ownerType.GetField(name, flags);
            if (field != null) return field.FieldType;
            var prop = ownerType.GetProperty(name, flags);
            if (prop != null) return prop.PropertyType;
            return null;
        }

        private static string CSharpTypeName(System.Type type)
        {
            if (type.IsGenericType)
            {
                var name = type.Name.Split('`')[0];
                var genArgs = type.GetGenericArguments();
                return $"{name}<{string.Join(", ", genArgs.Select(t => CSharpTypeName(t)))}>";
            }
            if (type.IsArray)
            {
                return $"{CSharpTypeName(type.GetElementType())}[]";
            }
            return type.Name;
        }

        /// <summary>
        /// 获取序列化字段的字符串值
        /// </summary>
        private static string GetFieldValueString(SerializedProperty prop)
        {
            switch (prop.propertyType)
            {
                case SerializedPropertyType.Integer:
                    return prop.intValue.ToString();
                case SerializedPropertyType.Boolean:
                    return prop.boolValue ? "true" : "false";
                case SerializedPropertyType.Float:
                    return prop.floatValue.ToString("F2");
                case SerializedPropertyType.String:
                    return prop.stringValue ?? "";
                case SerializedPropertyType.Color:
                    return prop.colorValue.ToString();
                case SerializedPropertyType.Vector2:
                    return prop.vector2Value.ToString();
                case SerializedPropertyType.Vector3:
                    return prop.vector3Value.ToString();
                case SerializedPropertyType.Vector4:
                    return prop.vector4Value.ToString();
                case SerializedPropertyType.Vector2Int:
                    return prop.vector2IntValue.ToString();
                case SerializedPropertyType.Vector3Int:
                    return prop.vector3IntValue.ToString();
                case SerializedPropertyType.Quaternion:
                    return prop.quaternionValue.ToString();
                case SerializedPropertyType.Rect:
                    return prop.rectValue.ToString();
                case SerializedPropertyType.Bounds:
                    return prop.boundsValue.ToString();
                case SerializedPropertyType.Enum:
                    return $"{prop.enumDisplayNames[prop.enumValueIndex]} ({prop.enumValueIndex})";
                case SerializedPropertyType.ObjectReference:
                    if (prop.objectReferenceValue == null) return "null";
                    return $"{prop.objectReferenceValue.name} ({prop.objectReferenceValue.GetType().Name})";
                case SerializedPropertyType.AnimationCurve:
                    return prop.animationCurveValue?.ToString() ?? "null";
                case SerializedPropertyType.ArraySize:
                    return prop.intValue.ToString();
                case SerializedPropertyType.Generic:
                    return $"[{prop.arraySize} elements]";
                default:
                    return prop.propertyType.ToString();
            }
        }

        /// <summary>
        /// 查找引用了指定 GameObject 的所有场景物体
        /// </summary>
        public static FindReferencesResult FindReferences(string? parametersJson)
        {
            if (string.IsNullOrEmpty(parametersJson))
            {
                throw new Exception("target_path or target_instance_id is required");
            }

            var parsed = JsonConvert.DeserializeObject<XrefParams>(parametersJson!);
            if (parsed == null)
            {
                throw new Exception("Invalid parameters");
            }

            // 定位目标 GameObject（instance_id 优先于 target_path）
            GameObject? targetGo = null;
            if (parsed.target_instance_id.HasValue && parsed.target_instance_id.Value != 0)
            {
                targetGo = ScenePathUtil.GetGameObjectById(parsed.target_instance_id.Value);
            }
            else if (!string.IsNullOrEmpty(parsed.target_path))
            {
                targetGo = ScenePathUtil.GetGameObject(parsed!.target_path!);
            }

            if (targetGo == null)
            {
                throw new Exception("Target object not found");
            }

            var maxResults = parsed.max_results > 0 ? parsed.max_results : 50;

            // 构建匹配集合：GO 本身 + 所有 Component
            var matchSet = new HashSet<UnityEngine.Object>();
            matchSet.Add(targetGo);
            foreach (var comp in targetGo.GetComponents<Component>())
            {
                if (comp != null) matchSet.Add(comp);
            }

            var references = new List<ReferenceEntry>();

            // 遍历所有已加载场景
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;

                foreach (var root in scene.GetRootGameObjects())
                {
                    SearchReferencesRecursive(root, matchSet, maxResults, references);
                    if (references.Count >= maxResults) break;
                }
                if (references.Count >= maxResults) break;
            }

            // DontDestroyOnLoad 场景不在 SceneManager 场景列表中，单独枚举（播放态有内容）
            if (references.Count < maxResults)
            {
                var ddolRoots = new List<GameObject>();
                SceneAddress.CollectDontDestroyOnLoadRoots(ddolRoots);
                foreach (var root in ddolRoots)
                {
                    SearchReferencesRecursive(root, matchSet, maxResults, references);
                    if (references.Count >= maxResults) break;
                }
            }

            // 截断到 maxResults
            var wasTruncated = references.Count > maxResults;
            if (wasTruncated)
            {
                references = references.GetRange(0, maxResults);
            }

            return new FindReferencesResult
            {
                target = new ReferenceTargetEntry
                {
                    name = targetGo.name,
                    path = ScenePathUtil.GetPath(targetGo),
                    instance_id = targetGo.GetInstanceID()
                },
                references = references,
                count = references.Count,
                truncated = wasTruncated
            };
        }

        /// <summary>
        /// 递归搜索物体及其子物体的所有属性引用
        /// </summary>
        private static void SearchReferencesRecursive(GameObject obj, HashSet<UnityEngine.Object> matchSet, int maxResults, List<ReferenceEntry> results)
        {
            if (results.Count >= maxResults) return;

            // 防御：对象可能在遍历中途被所属系统销毁重建（如 Imposter Camera），跳过而不是让整个搜索失败
            if (obj == null) return;

            // 检查该物体每个 Component 的属性
            foreach (var comp in obj.GetComponents<Component>())
            {
                if (comp == null) continue;
                CheckComponentReferences(comp, matchSet, maxResults, results);
                if (results.Count >= maxResults) return;
            }

            // 递归子物体
            foreach (Transform child in obj.transform)
            {
                SearchReferencesRecursive(child.gameObject, matchSet, maxResults, results);
                if (results.Count >= maxResults) return;
            }
        }

        /// <summary>
        /// 检查单个 Component 的所有序列化属性是否有引用匹配
        /// </summary>
        private static void CheckComponentReferences(Component comp, HashSet<UnityEngine.Object> matchSet, int maxResults, List<ReferenceEntry> results)
        {
            var so = new SerializedObject(comp);
            var prop = so.GetIterator();

            // Next(true) 进入第一个属性
            if (!prop.Next(true)) return;

            do
            {
                // 跳过不需要检查的属性
                if (ShouldSkipProperty(prop)) continue;

                if (prop.propertyType == SerializedPropertyType.ObjectReference)
                {
                    var refObj = prop.objectReferenceValue;
                    if (refObj != null && matchSet.Contains(refObj))
                    {
                        var sourceGo = comp.gameObject;
                        results.Add(new ReferenceEntry
                        {
                            source = new ReferenceTargetEntry
                            {
                                name = sourceGo.name,
                                path = ScenePathUtil.GetPath(sourceGo),
                                instance_id = sourceGo.GetInstanceID()
                            },
                            component = comp.GetType().Name,
                            property = prop.propertyPath,
                            matched_type = refObj.GetType().Name
                        });

                        if (results.Count >= maxResults) return;
                    }
                }
            }
            while (prop.Next(false));
        }

        /// <summary>
        /// 判断是否应跳过该属性（编辑器内部属性、脚本引用等）
        /// </summary>
        private static bool ShouldSkipProperty(SerializedProperty property)
        {
            var name = property.name;
            if (name == "m_Script" || name == "script") return true;
            if (name == "m_GameObject") return true;
            if (name == "m_Father") return true;
            if (name.StartsWith("m_Editor") || name == "m_Enabled") return true;
            return false;
        }

        /// <summary>
        /// 强制刷新资产数据库，触发 Unity 重新编译脚本。
        /// Play 模式下自动停止。意图登记到 PendingActionQueue（跨域重载可恢复），
        /// 由 EditorApplication.update 空闲时执行，立即返回避免阻塞管道通信。
        /// 不用 EditorApplication.delayCall（窗口失焦时可能不触发）；update 是主循环 tick，后台也持续运行。
        /// 重入锚由信封级 timestamp 承担（CommandHandler 打在请求接收时刻，恒早于执行器的 marker 日志），
        /// agent 可直接作为 get_logs/await_log 的 since 参数。
        /// </summary>
        public static RefreshAssetsResult RefreshAssets(string? _ = null)
        {
            var wasPlaying = PlayModeOverrideForTest ?? EditorApplication.isPlaying;
            var playModeBefore = wasPlaying ? "playing" : "edit";
            var playModeAction = wasPlaying ? "stop_for_refresh" : "none";

            if (wasPlaying)
            {
                var enter = TaskRegistry.ListActiveAndRecent()
                    .FirstOrDefault(t => t.kind == "play_mode" && t.status == TaskRegistry.StatusWorking);
                if (enter != null)
                {
                    return new RefreshAssetsResult
                    {
                        success = false,
                        status = "busy",
                        error = "A play_mode enter is still pending; wait for it before refreshing.",
                        blocking_task_id = enter.task_id,
                        play_mode_before = playModeBefore,
                        play_mode_action = playModeAction,
                        play_mode_after = "pending",
                        will_resume = false,
                    };
                }
            }

            // 编译裁决（2026-10-31 BioMed 误判事故）：必须在 wire handler 内算——本响应立即返回，
            // 实际刷新在后续 update tick 才跑（PendingActionQueue），pre-state 语义恰好正确（stale
            // 列表 = 本次刷新将要编译的程序集）。源 vs dll mtime 的关系式判定只在这里可靠，
            // agent 不再需要手搓墙钟阈值（那正是 20 分钟盲循环的失败链）。故障时 fail-open：
            // 裁决缺席绝不能拖垮 refresh 本身。
            RefreshCompileNote.ScriptCompileVerdict? verdict = null;
            try
            {
                verdict = BuildScriptCompileVerdict();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UnityUse] script_compile verdict failed (refresh continues): {ex.Message}");
                verdict = new RefreshCompileNote.ScriptCompileVerdict
                {
                    state = RefreshCompileNote.StateUnavailable,
                    note = $"pre-refresh compile verdict unavailable: {ex.Message}",
                };
            }

            // pre-state 只回答请求时已知事实；未导入新增/删除由 post-state 终态兜底。
            var taskId = TaskRegistry.Schedule(KindRefreshAssets);
            PendingActionQueue.Enqueue(
                taskId, KindRefreshAssets, RefreshTaskCoordinator.CreatePayload(verdict?.state, playModeBefore),
                PendingActionQueue.PolicyPreserve, MarkerRefreshTriggered);

            var msg = wasPlaying
                ? "Play exit requested. Refresh starts after EnteredEditMode; Play will NOT be resumed automatically."
                : "Refreshing in progress, that may take a while.";

            return new RefreshAssetsResult
            {
                success = true,
                task_id = taskId,
                status = TaskRegistry.StatusWorking,
                completion_marker = $"task completed id={taskId}",
                message = msg,
                script_compile = verdict,
                play_mode_before = playModeBefore,
                play_mode_action = playModeAction,
                play_mode_after = "pending",
                will_resume = false,
            };
        }

        /// <summary>
        /// 采集编译裁决的原始事实（stale/never/failed 三列表 + 最新 dll mtime + 焦点态），
        /// 组装交给 RefreshCompileNote.Compose（纯函数，headless 单测锁定）。
        /// never 自查 dll 存在性：FindStaleAssemblies 故意跳过无 dll 的程序集（run_tests 防线
        /// 语义承重，不能改），refresh 语境需要把"首次编译未跑"如实报出。
        /// </summary>
        internal static RefreshCompileNote.ScriptCompileVerdict BuildScriptCompileVerdict(bool preState = true)
        {
            var raced = new Dictionary<string, List<string>>();
            var stale = TestCommands.FindStaleAssemblies(null, raced);

            var never = new List<string>();
            string? newestDllMtime = null;
            var newest = DateTime.MinValue;
            var projectRoot = System.IO.Directory.GetParent(Application.dataPath)!.FullName;
            var dllDir = System.IO.Path.Combine(projectRoot, "Library", "ScriptAssemblies");
            foreach (var asm in CompilationPipeline.GetAssemblies())
            {
                var dllPath = System.IO.Path.Combine(dllDir, asm.name + ".dll");
                if (!System.IO.File.Exists(dllPath))
                {
                    never.Add(asm.name);
                    continue;
                }
                var t = System.IO.File.GetLastWriteTimeUtc(dllPath);
                if (t > newest) newest = t;
            }
            if (newest > DateTime.MinValue)
                newestDllMtime = newest.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

            var failed = new List<RefreshCompileNote.FailedCompile>();
            var blocked = new List<RefreshCompileNote.BlockedCompile>();
            try
            {
                // Status() 内含惰性清扫 + 归因分类（NU-56）：本轮因上游失败被跳过的程序集是
                // "被阻塞"而非"失败"，不进 failed/first_error——曾把已修好的程序集报成当前失败
                var status = CompileErrorLedger.Status();
                failed = status.Failed.Select(f => new RefreshCompileNote.FailedCompile
                {
                    Assembly = f.Assembly,
                    ErrorCount = f.Count,
                    FirstError = f.First,
                }).ToList();
                blocked = status.Blocked.Select(b => new RefreshCompileNote.BlockedCompile
                {
                    Assembly = b.Assembly,
                    BlockedBy = b.BlockedBy,
                }).ToList();
            }
            catch (Exception ex)
            {
                // 台账故障不拖垮裁决（fail-open 与台账自身策略一致：防线退回 stale/up_to_date 层）
                Debug.LogWarning($"[UnityUse] script_compile: ledger query failed: {ex.Message}");
            }

            return RefreshCompileNote.Compose(stale, never, failed, EditorApplication.isFocused, newestDllMtime, preState, raced, blocked);
        }

    }

    /// <summary>
    /// 搜索结果
    /// </summary>
    [Serializable]
    internal class FindResult
    {
        public string query = string.Empty;
        public List<GameObjectInfo> results = new();
        public int count = 0;
        /// <summary>
        /// 结果是否因达到 max_results 上限而被截断（可能有更多未返回的结果）
        /// </summary>
        public bool truncated = false;
    }

    #region Parameter Classes

    [Serializable]
    internal class LhParams
    {
        public string path = "/";
        public int? instance_id = null;
        public int depth = 1;
        public bool include_inactive = true;
        public string? asset_path = null;
        public bool scripts_only = false;
        public bool include_prefab_info = false;
    }

    [Serializable]
    internal class GetObjParams
    {
        public string scene_path = string.Empty;
        public int? instance_id = null;
        public string? asset_path = null;
        public bool include_prefab_info = false;
        public bool include_prefab_overrides = false;
        /// <summary>附带子物体导航摘要（children_summary：total/truncated/items，items 上限 100）。默认 false。</summary>
        public bool children = false;
        /// <summary>
        /// 字段过滤（2026-10）：只返回按名匹配（忽略大小写；条目 key 去 m_ 前缀后比较）的
        /// 字段/属性，未命中名进结果 missing 列表。null/空 = 全量转储（默认，行为不变）。
        /// </summary>
        public List<string>? props = null;
    }

    [Serializable]
    internal class FindParams
    {
        public string query = string.Empty;
        public bool use_regex = false;
        public string? type = null;
        public bool include_inactive = true;
        public int max_results = 100;
        /// <summary>
        /// 搜索根节点路径，指定后只在该物体及其子物体中搜索
        /// </summary>
        public string? path = null;
        /// <summary>
        /// 搜索根节点的 InstanceId，指定后只在该物体及其子物体中搜索（优先于 path）
        /// </summary>
        public int? instance_id = null;
    }

    [Serializable]
    internal class Vector3Data
    {
        public float x = 0f;
        public float y = 0f;
        public float z = 0f;

        public static Vector3Data From(Vector3 v) => new() { x = v.x, y = v.y, z = v.z };
        public Vector3 ToVector3() => new(x, y, z);
    }

    /// <summary>
    /// Quaternion 的 JSON 载荷 DTO。Quaternion/Vector3 不能直接放进 JSON 序列化的载荷类：
    /// Vector3.normalized 等属性返回自身类型，反射序列化会无限递归（self-referencing loop）。
    /// </summary>
    [Serializable]
    internal class QuaternionData
    {
        public float x = 0f;
        public float y = 0f;
        public float z = 0f;
        public float w = 1f;

        public static QuaternionData From(Quaternion q) => new() { x = q.x, y = q.y, z = q.z, w = q.w };
        public Quaternion ToQuaternion() => new(x, y, z, w);
    }

    [Serializable]
    internal class XrefParams
    {
        public string? target_path = null;
        public int? target_instance_id = null;
        public int max_results = 50;
    }

    [Serializable]
    internal class FindReferencesResult
    {
        public ReferenceTargetEntry? target;
        public List<ReferenceEntry> references = new();
        public int count = 0;
        public bool truncated = false;
    }

    [Serializable]
    internal class ReferenceTargetEntry
    {
        public string name = "";
        public string path = "";
        public int instance_id = 0;
    }

    [Serializable]
    internal class ReferenceEntry
    {
        public ReferenceTargetEntry source = new();
        public string component = "";
        public string property = "";
        public string matched_type = "";
    }

    [Serializable]
    internal class RefreshAssetsResult
    {
        public bool success;
        public string task_id = "";
        public string status = "";
        public string completion_marker = "";
        public string message = "";
        public string? error;
        public string play_mode_before = "edit";
        public string play_mode_action = "none";
        public string play_mode_after = "pending";
        public bool will_resume;
        public string blocking_task_id = "";
        /// <summary>import 前的关系式裁决；未导入的新建/删除文件不在该快照中。</summary>
        public RefreshCompileNote.ScriptCompileVerdict? script_compile;
    }

    #endregion
}