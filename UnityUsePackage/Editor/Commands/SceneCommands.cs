using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using UnityEditor;
using UnityUse.Runtime.Models;

namespace UnityUse.Editor.Commands
{
    /// <summary>
    /// 场景命令处理器
    /// </summary>
    public static class SceneCommands
    {
        /// <summary>
        /// 列举场景层级
        /// </summary>
        public static HierarchyListResult ListHierarchy(string? parametersJson)
        {
            var path = "/";
            var depth = 1;
            var includeInactive = true;
            var scriptsOnly = false;
            int? instanceId = null;
            LhParams? parsed = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                parsed = JsonConvert.DeserializeObject<LhParams>(parametersJson);
                if (parsed != null)
                {
                    if (!string.IsNullOrEmpty(parsed.path)) path = parsed.path;
                    if (parsed.instance_id.HasValue && parsed.instance_id.Value != 0) instanceId = parsed.instance_id;
                    if (parsed.depth > 0) depth = parsed.depth;
                    includeInactive = parsed.include_inactive;
                    scriptsOnly = parsed.scripts_only;
                }
            }

            var result = new HierarchyListResult { path = path };

            // asset_path 分支：加载 Prefab 并列举其子物体层级
            if (!string.IsNullOrEmpty(parsed?.asset_path))
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(parsed.asset_path);
                if (asset == null)
                    throw new Exception($"Asset not found at path: {parsed.asset_path}");
                if (asset is not GameObject prefabGo)
                    throw new Exception($"Not a Prefab (GameObject): {asset.GetType().Name}. asset_path only supports Prefab.");
                var rootInfo = GetObjectInfo(prefabGo, 0, true, scriptsOnly);
                if (rootInfo != null)
                {
                    rootInfo.children = ListChildren(prefabGo.transform, depth, includeInactive, scriptsOnly);
                    result.children = new List<GameObjectInfo> { rootInfo };
                }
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
                result.children = ListChildren(go.transform, depth, includeInactive, scriptsOnly);
                return result;
            }

            if (path == "/")
            {
                result.children = ListRootObjects(depth, includeInactive, scriptsOnly);
            }
            else
            {
                var obj = ScenePathUtil.GetGameObject(path);
                if (obj == null)
                {
                    throw new Exception($"Object not found at path: {path}");
                }
                // 包含目标物体自身作为根节点，再递归列出子物体
                var rootInfo = GetObjectInfo(obj, depth, true, scriptsOnly);
                if (rootInfo != null)
                {
                    rootInfo.children = ListChildren(obj.transform, depth, includeInactive, scriptsOnly);
                    result.children = new List<GameObjectInfo> { rootInfo };
                }
            }

            return result;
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

            var parsed = JsonConvert.DeserializeObject<GetObjParams>(parametersJson);
            if (parsed == null)
            {
                throw new Exception("Invalid parameters");
            }

            // 优先级：asset_path > instance_id > scene_path
            if (!string.IsNullOrEmpty(parsed.asset_path))
                return GetObjectByAssetPath(parsed.asset_path);

            if (parsed.instance_id.HasValue && parsed.instance_id.Value != 0)
            {
                var obj = EditorUtility.InstanceIDToObject(parsed.instance_id.Value);
                if (obj == null)
                    throw new Exception($"Object not found with instance_id: {parsed.instance_id.Value}");
                if (obj is not GameObject go)
                    throw new Exception($"Not a GameObject: {obj.GetType().Name}");
                return GetObjectDetail(go);
            }

            if (!string.IsNullOrEmpty(parsed.scene_path))
            {
                var obj = ScenePathUtil.GetGameObject(parsed.scene_path);
                if (obj == null)
                    throw new Exception($"Object not found at path: {parsed.scene_path}");
                return GetObjectDetail(obj);
            }

            throw new Exception("scene_path, instance_id, or asset_path is required");
        }

        /// <summary>
        /// 通过资产路径加载资产并返回详情（支持 Prefab 和 ScriptableObject）
        /// </summary>
        private static AssetInfo GetObjectByAssetPath(string assetPath)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (asset == null)
                throw new Exception($"Asset not found at path: {assetPath}");

            if (asset is GameObject go)
            {
                var info = GetObjectDetail(go);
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
                var parsed = JsonConvert.DeserializeObject<FindParams>(parametersJson);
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
                componentType = FindComponentType(typeFilter);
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
                rootObj = ScenePathUtil.GetGameObject(rootPath);
                if (rootObj == null)
                {
                    throw new Exception($"Object not found at path: {rootPath}");
                }
            }

            if (rootObj != null)
            {
                SearchRecursive(rootObj, query, regex, componentType, includeInactive, ref count, maxResults, results);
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
                        SearchRecursive(root, query, regex, componentType, includeInactive, ref count, maxResults, results);
                        if (count >= maxResults) break;
                    }
                    if (count >= maxResults) break;
                }
            }

            return new FindResult { query = query, results = results, count = results.Count };
        }

        /// <summary>
        /// 查找组件类型（支持简单名称和完整名称）
        /// </summary>
        private static System.Type? FindComponentType(string typeName)
        {
            // 1. 先尝试完整名称（包含命名空间）
            var type = System.Type.GetType(typeName);
            if (type != null) return type;

            // 2. 遍历所有已加载程序集，按简单名称查找
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    type = asm.GetTypes().FirstOrDefault(t =>
                        t.Name == typeName ||  // 简单名称匹配
                        t.FullName == typeName // 完整名称匹配
                    );
                    if (type != null) return type;
                }
                catch (System.Reflection.ReflectionTypeLoadException)
                {
                    // 某些程序集可能无法加载所有类型，跳过
                    continue;
                }
            }

            return null;
        }



        #region Private Methods

        private static List<GameObjectInfo> ListRootObjects(int depth, bool includeInactive, bool scriptsOnly = false)
        {
            var list = new List<GameObjectInfo>();

            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;

                foreach (var root in scene.GetRootGameObjects())
                {
                    if (!includeInactive && !root.activeInHierarchy) continue;
                    var info = GetObjectInfo(root, depth, true, scriptsOnly);
                    if (info != null) list.Add(info);
                }
            }

            return list;
        }

        private static List<GameObjectInfo> ListChildren(Transform parent, int depth, bool includeInactive, bool scriptsOnly = false)
        {
            var list = new List<GameObjectInfo>();

            foreach (Transform child in parent)
            {
                if (!includeInactive && !child.gameObject.activeInHierarchy) continue;
                var info = GetObjectInfo(child.gameObject, depth, true, scriptsOnly);
                if (info != null) list.Add(info);
            }

            return list;
        }


        private static GameObjectInfo? GetObjectInfo(GameObject obj, int remainingDepth, bool includeComponents, bool scriptsOnly = false)
        {
            var info = new GameObjectInfo
            {
                instance_id = obj.GetInstanceID(),
                name = obj.name,
                path = ScenePathUtil.GetPath(obj),
                active = obj.activeInHierarchy,
                active_self = obj.activeSelf,
                childCount = obj.transform.childCount,
                tag = obj.tag,
                layer = obj.layer
            };

            if (includeComponents)
            {
                if (scriptsOnly)
                {
                    // 只枚举 MonoBehaviour 脚本
                    foreach (var mb in obj.GetComponents<MonoBehaviour>())
                    {
                        if (mb == null)
                        {
                            info.components.Add("MISSING SCRIPT");
                            info.componentDetails.Add(new ComponentDetail { type = "MISSING SCRIPT", enabled = null });
                            continue;
                        }
                        var typeName = mb.GetType().Name;
                        info.components.Add(typeName);
                        info.componentDetails.Add(new ComponentDetail
                        {
                            type = typeName,
                            enabled = mb.enabled
                        });
                    }
                }
                else
                {
                    foreach (var comp in obj.GetComponents<Component>())
                    {
                        if (comp == null) continue;
                        info.components.Add(comp.GetType().Name);
                    }
                }
            }

            // Populate children if there's remaining depth >= 1
            if (remainingDepth >= 1 && obj.transform.childCount > 0)
            {
                var children = new List<GameObjectInfo>();
                foreach (Transform child in obj.transform)
                {
                    var childInfo = GetObjectInfo(child.gameObject, remainingDepth - 1, includeComponents, scriptsOnly);
                    if (childInfo != null) children.Add(childInfo);
                }
                if (children.Count > 0)
                {
                    info.children = children;
                }
            }

            // scriptsOnly 模式：剪枝 - 无脚本且无子物体则返回 null
            if (scriptsOnly && info.components.Count == 0 && (info.children == null || info.children.Count == 0))
            {
                return null;
            }

            return info;
        }

        /// <summary>
        /// 获取物体的详细信息（包含组件属性）
        /// </summary>
        private static GameObjectInfo GetObjectDetail(GameObject obj)
        {
            var info = new GameObjectInfo
            {
                instance_id = obj.GetInstanceID(),
                name = obj.name,
                path = ScenePathUtil.GetPath(obj),
                active = obj.activeInHierarchy,
                active_self = obj.activeSelf,
                childCount = obj.transform.childCount,
                tag = obj.tag,
                layer = obj.layer
            };

            foreach (var comp in obj.GetComponents<Component>())
            {
                if (comp == null)
                {
                    info.components.Add("Missing Script");
                    continue;
                }

                var typeName = comp.GetType().Name;
                info.components.Add(typeName);

                // 获取组件属性
                var properties = ComponentPropertyPrinter.GetComponentProperties(comp);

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
                    properties = properties ?? string.Empty
                });
            }

            return info;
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

        private static void SearchRecursive(GameObject obj, string query, System.Text.RegularExpressions.Regex? regex, System.Type? componentType, bool includeInactive, ref int count, int maxResults, List<GameObjectInfo> results)
        {
            if (count >= maxResults) return;

            if (!includeInactive && !obj.activeInHierarchy) return;

            // 检查类型过滤
            bool hasComponent = componentType == null || obj.GetComponent(componentType) != null;

            // 检查名称匹配
            bool nameMatches = string.IsNullOrEmpty(query);
            if (!nameMatches)
            {
                if (regex != null)
                {
                    nameMatches = regex.IsMatch(obj.name);
                }
                else
                {
                    nameMatches = obj.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }

            // 同时满足名称和类型条件时添加结果
            if (nameMatches && hasComponent)
            {
                results.Add(GetObjectInfo(obj, 0, false));
                count++;
                if (count >= maxResults) return;
            }

            // 递归搜索子物体
            foreach (Transform child in obj.transform)
            {
                SearchRecursive(child.gameObject, query, regex, componentType, includeInactive, ref count, maxResults, results);
                if (count >= maxResults) return;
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

            var parsed = JsonConvert.DeserializeObject<XrefParams>(parametersJson);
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
                targetGo = ScenePathUtil.GetGameObject(parsed.target_path);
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

            // 截断到 maxResults
            if (references.Count > maxResults)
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
                count = references.Count
            };
        }

        /// <summary>
        /// 递归搜索物体及其子物体的所有属性引用
        /// </summary>
        private static void SearchReferencesRecursive(GameObject obj, HashSet<UnityEngine.Object> matchSet, int maxResults, List<ReferenceEntry> results)
        {
            if (results.Count >= maxResults) return;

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

        #endregion
    }

    /// <summary>
    /// 搜索结果
    /// </summary>
    [Serializable]
    public class FindResult
    {
        public string query = string.Empty;
        public List<GameObjectInfo> results = new();
        public int count = 0;
    }

    #region Parameter Classes

    [Serializable]
    public class LhParams
    {
        public string path = "/";
        public int? instance_id = null;
        public int depth = 1;
        public bool include_inactive = true;
        public string asset_path = null;
        public bool scripts_only = false;
    }

    [Serializable]
    public class GetObjParams
    {
        public string scene_path = string.Empty;
        public int? instance_id = null;
        public string asset_path = null;
    }

    [Serializable]
    public class FindParams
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
    public class Vector3Data
    {
        public float x = 0f;
        public float y = 0f;
        public float z = 0f;
    }

    [Serializable]
    public class XrefParams
    {
        public string? target_path = null;
        public int? target_instance_id = null;
        public int max_results = 50;
    }

    [Serializable]
    public class FindReferencesResult
    {
        public ReferenceTargetEntry? target;
        public List<ReferenceEntry> references = new();
        public int count = 0;
    }

    [Serializable]
    public class ReferenceTargetEntry
    {
        public string name = "";
        public string path = "";
        public int instance_id = 0;
    }

    [Serializable]
    public class ReferenceEntry
    {
        public ReferenceTargetEntry source = new();
        public string component = "";
        public string property = "";
        public string matched_type = "";
    }

    #endregion
}