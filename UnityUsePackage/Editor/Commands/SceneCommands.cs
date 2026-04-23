using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using UnityEditor;
using UnityUse.Editor.Models;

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
            LhParams? parsed = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                parsed = JsonConvert.DeserializeObject<LhParams>(parametersJson);
                if (parsed != null)
                {
                    if (!string.IsNullOrEmpty(parsed.path)) path = parsed.path;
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
                result.children = ListChildren(obj.transform, depth, includeInactive, scriptsOnly);
            }

            return result;
        }

        /// <summary>
        /// 获取 GameObject 详情（支持场景物体和 Prefab）
        /// </summary>
        public static GameObjectInfo GetObject(string? parametersJson)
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
        /// 通过资产路径加载 Prefab 并返回详情
        /// </summary>
        private static GameObjectInfo GetObjectByAssetPath(string assetPath)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (asset == null)
                throw new Exception($"Asset not found at path: {assetPath}");

            if (asset is not GameObject prefabGo)
                throw new Exception($"Not a Prefab (GameObject): {asset.GetType().Name}. asset_path only supports Prefab.");

            var info = GetObjectDetail(prefabGo);
            info.asset_path = assetPath;
            info.asset_guid = AssetDatabase.AssetPathToGUID(assetPath);
            info.asset_type = "prefab";
            return info;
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
                    var info = GetObjectInfo(root, depth - 1, true, scriptsOnly);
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
                var info = GetObjectInfo(child.gameObject, depth - 1, true, scriptsOnly);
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

    #endregion
}