using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using UnityMcp.Editor.Models;

namespace UnityMcp.Editor.Commands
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

            if (!string.IsNullOrEmpty(parametersJson))
            {
                var parsed = JsonConvert.DeserializeObject<LhParams>(parametersJson);
                if (parsed != null)
                {
                    if (!string.IsNullOrEmpty(parsed.path)) path = parsed.path;
                    if (parsed.depth > 0) depth = parsed.depth;
                    includeInactive = parsed.include_inactive;
                }
            }

            var result = new HierarchyListResult { path = path };

            if (path == "/")
            {
                result.children = ListRootObjects(depth, includeInactive);
            }
            else
            {
                var obj = ScenePathUtil.GetGameObject(path);
                if (obj == null)
                {
                    throw new Exception($"Object not found at path: {path}");
                }
                result.children = ListChildren(obj.transform, depth, includeInactive);
            }

            return result;
        }

        /// <summary>
        /// 获取物体详情
        /// </summary>
        public static GameObjectInfo GetObject(string? parametersJson)
        {
            if (string.IsNullOrEmpty(parametersJson))
            {
                throw new Exception("path is required");
            }

            var parsed = JsonConvert.DeserializeObject<GetObjParams>(parametersJson);
            if (parsed == null || string.IsNullOrEmpty(parsed.path))
            {
                throw new Exception("path is required");
            }

            var obj = ScenePathUtil.GetGameObject(parsed.path);
            if (obj == null)
            {
                throw new Exception($"Object not found at path: {parsed.path}");
            }

            return GetObjectDetail(obj);
        }

        /// <summary>
        /// 搜索场景物体
        /// </summary>
        public static FindResult FindObjects(string? parametersJson)
        {
            var query = "";
            var includeInactive = true;
            var maxResults = 100;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                var parsed = JsonConvert.DeserializeObject<FindParams>(parametersJson);
                if (parsed != null)
                {
                    query = parsed.query ?? "";
                    includeInactive = parsed.include_inactive;
                    maxResults = parsed.max_results;
                }
            }

            if (string.IsNullOrEmpty(query))
            {
                throw new Exception("query is required");
            }

            var results = new List<GameObjectInfo>();
            var count = 0;

            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;

                foreach (var root in scene.GetRootGameObjects())
                {
                    SearchRecursive(root, query, includeInactive, ref count, maxResults, results);
                    if (count >= maxResults) break;
                }
                if (count >= maxResults) break;
            }

            return new FindResult { query = query, results = results, count = results.Count };
        }

        /// <summary>
        /// 设置组件的 Asset 引用属性
        /// </summary>
        public static SetAssetRefResult SetAssetReference(string? parametersJson)
        {
            if (string.IsNullOrEmpty(parametersJson))
            {
                throw new Exception("parameters are required");
            }

            var parsed = JsonConvert.DeserializeObject<SetAssetRefParams>(parametersJson);
            if (parsed == null || string.IsNullOrEmpty(parsed.path))
            {
                throw new Exception("path is required");
            }
            if (string.IsNullOrEmpty(parsed.component_type))
            {
                throw new Exception("component_type is required");
            }
            if (string.IsNullOrEmpty(parsed.property_name))
            {
                throw new Exception("property_name is required");
            }
            if (string.IsNullOrEmpty(parsed.asset_path))
            {
                throw new Exception("asset_path is required");
            }

            // 获取 GameObject
            var obj = ScenePathUtil.GetGameObject(parsed.path);
            if (obj == null)
            {
                throw new Exception($"Object not found at path: {parsed.path}");
            }

            // 获取组件
            var componentType = ScriptExecutor.ReflectionHelper.ResolveType(parsed.component_type);
            if (componentType == null)
            {
                throw new Exception($"Component type not found: {parsed.component_type}");
            }

            var component = obj.GetComponent(componentType);
            if (component == null)
            {
                throw new Exception($"Component {parsed.component_type} not found on {parsed.path}");
            }

            // 解析 Asset 路径
            var assetPath = parsed.asset_path;
            if (!assetPath.StartsWith("Assets/"))
            {
                assetPath = "Assets/" + assetPath;
            }

            // 加载 Asset
            var assetType = ScriptExecutor.ReflectionHelper.ResolveType(parsed.asset_type ?? "UnityEngine.Object");
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath(assetPath, assetType);
            if (asset == null)
            {
                throw new Exception($"Asset not found at path: {assetPath}");
            }

            // 设置属性
            var success = ScriptExecutor.ReflectionHelper.SetProperty(component, parsed.property_name, asset);
            if (!success)
            {
                throw new Exception($"Failed to set property {parsed.property_name}");
            }

            UnityEditor.EditorUtility.SetDirty(obj);

            return new SetAssetRefResult
            {
                success = true,
                path = parsed.path,
                component_type = parsed.component_type,
                property_name = parsed.property_name,
                asset_path = assetPath
            };
        }


        #region Private Methods

        private static List<GameObjectInfo> ListRootObjects(int depth, bool includeInactive)
        {
            var list = new List<GameObjectInfo>();

            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;

                foreach (var root in scene.GetRootGameObjects())
                {
                    if (!includeInactive && !root.activeInHierarchy) continue;
                    list.Add(GetObjectInfo(root, depth > 0));

                    if (depth > 1)
                    {
                        AddChildrenRecursive(root.transform, depth - 1, includeInactive, list);
                    }
                }
            }

            return list;
        }

        private static List<GameObjectInfo> ListChildren(Transform parent, int depth, bool includeInactive)
        {
            var list = new List<GameObjectInfo>();

            foreach (Transform child in parent)
            {
                if (!includeInactive && !child.gameObject.activeInHierarchy) continue;
                list.Add(GetObjectInfo(child.gameObject, depth > 0));

                if (depth > 1)
                {
                    AddChildrenRecursive(child, depth - 1, includeInactive, list);
                }
            }

            return list;
        }

        private static void AddChildrenRecursive(Transform parent, int remainingDepth, bool includeInactive, List<GameObjectInfo> list)
        {
            foreach (Transform child in parent)
            {
                if (!includeInactive && !child.gameObject.activeInHierarchy) continue;
                list.Add(GetObjectInfo(child.gameObject, remainingDepth > 0));

                if (remainingDepth > 1)
                {
                    AddChildrenRecursive(child, remainingDepth - 1, includeInactive, list);
                }
            }
        }

        private static GameObjectInfo GetObjectInfo(GameObject obj, bool includeComponents)
        {
            var info = new GameObjectInfo
            {
                name = obj.name,
                path = ScenePathUtil.GetPath(obj),
                active = obj.activeInHierarchy,
                childCount = obj.transform.childCount,
                tag = obj.tag,
                layer = obj.layer
            };

            if (includeComponents)
            {
                foreach (var comp in obj.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    info.components.Add(comp.GetType().Name);
                }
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
                name = obj.name,
                path = ScenePathUtil.GetPath(obj),
                active = obj.activeInHierarchy,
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
                if (!string.IsNullOrEmpty(properties))
                {
                    info.componentDetails.Add(new ComponentDetail
                    {
                        type = typeName,
                        properties = properties
                    });
                }
            }

            return info;
        }

        private static void SearchRecursive(GameObject obj, string query, bool includeInactive, ref int count, int maxResults, List<GameObjectInfo> results)
        {
            if (count >= maxResults) return;

            if (!includeInactive && !obj.activeInHierarchy) return;

            // 检查名称是否匹配
            if (obj.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                results.Add(GetObjectInfo(obj, false));
                count++;
                if (count >= maxResults) return;
            }

            // 递归搜索子物体
            foreach (Transform child in obj.transform)
            {
                SearchRecursive(child.gameObject, query, includeInactive, ref count, maxResults, results);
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
    }

    [Serializable]
    public class GetObjParams
    {
        public string path = string.Empty;
    }

    [Serializable]
    public class FindParams
    {
        public string query = string.Empty;
        public bool include_inactive = true;
        public int max_results = 100;
    }

    [Serializable]
    public class Vector3Data
    {
        public float x = 0f;
        public float y = 0f;
        public float z = 0f;
    }

    [Serializable]
    public class SetAssetRefParams
    {
        public string path = string.Empty;
        public string component_type = string.Empty;
        public string property_name = string.Empty;
        public string asset_path = string.Empty;
        public string? asset_type;
    }

    [Serializable]
    public class SetAssetRefResult
    {
        public bool success;
        public string path = string.Empty;
        public string component_type = string.Empty;
        public string property_name = string.Empty;
        public string asset_path = string.Empty;
    }

    #endregion
}