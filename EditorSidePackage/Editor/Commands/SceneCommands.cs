using System;
using System.Collections.Generic;
using System.Linq;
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
                var parsed = JsonUtility.FromJson<LsParams>(parametersJson);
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

            var parsed = JsonUtility.FromJson<CatParams>(parametersJson);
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
                var parsed = JsonUtility.FromJson<FindParams>(parametersJson);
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
        /// 创建新的 GameObject
        /// </summary>
        public static CreateGameObjectResult CreateGameObject(string? parametersJson)
        {
            Debug.Log($"[UnityMCP] CreateGameObject received parametersJson: {parametersJson}");

            var name = "GameObject";
            Vector3 position = Vector3.zero;
            string? parentPath = null;
            var componentTypes = new List<string>();

            if (!string.IsNullOrEmpty(parametersJson))
            {
                var parsed = JsonUtility.FromJson<CreateGameObjectParams>(parametersJson);
                if (parsed != null)
                {
                    Debug.Log($"[UnityMCP] Parsed: name={parsed.name}, parent_path={parsed.parent_path}, position={parsed.position}");
                    if (!string.IsNullOrEmpty(parsed.name)) name = parsed.name;
                    if (parsed.position != null)
                    {
                        position = new Vector3(parsed.position.x, parsed.position.y, parsed.position.z);
                    }
                    parentPath = parsed.parent_path;
                    if (parsed.components != null) componentTypes = parsed.components;
                }
            }

            var result = new CreateGameObjectResult { success = false };

            try
            {
                GameObject newObj;
                Transform? parent = null;

                // 查找父物体
                if (!string.IsNullOrEmpty(parentPath))
                {
                    var parentObj = ScenePathUtil.GetGameObject(parentPath);
                    if (parentObj == null)
                    {
                        result.error = $"Parent object not found at path: {parentPath}";
                        return result;
                    }
                    parent = parentObj.transform;
                }

                // 创建 GameObject
                newObj = new GameObject(name);
                newObj.transform.position = position;

                // 设置父物体
                if (parent != null)
                {
                    newObj.transform.SetParent(parent);
                }

                // 添加组件
                foreach (var typeName in componentTypes)
                {
                    var compType = ResolveComponentType(typeName);
                    if (compType != null)
                    {
                        newObj.AddComponent(compType);
                    }
                    else
                    {
                        Debug.LogWarning($"Unknown component type: {typeName}");
                    }
                }

                result.success = true;
                result.game_object = GetObjectDetail(newObj);
            }
            catch (Exception ex)
            {
                result.error = ex.Message;
            }

            return result;
        }

        /// <summary>
        /// 为 GameObject 添加组件
        /// </summary>
        public static AddComponentResult AddComponent(string? parametersJson)
        {
            var result = new AddComponentResult { success = false };

            if (string.IsNullOrEmpty(parametersJson))
            {
                result.error = "path and component_type are required";
                return result;
            }

            var parsed = JsonUtility.FromJson<AddComponentParams>(parametersJson);
            if (parsed == null || string.IsNullOrEmpty(parsed.path) || string.IsNullOrEmpty(parsed.component_type))
            {
                result.error = "path and component_type are required";
                return result;
            }

            try
            {
                var obj = ScenePathUtil.GetGameObject(parsed.path);
                if (obj == null)
                {
                    result.error = $"Object not found at path: {parsed.path}";
                    return result;
                }

                var compType = ResolveComponentType(parsed.component_type, parsed.component_namespace);
                if (compType == null)
                {
                    result.error = $"Unknown component type: {parsed.component_type}";
                    return result;
                }

                obj.AddComponent(compType);
                result.success = true;
                result.component_type = compType.Name;
            }
            catch (Exception ex)
            {
                result.error = ex.Message;
            }

            return result;
        }

        /// <summary>
        /// 解析组件类型
        /// </summary>
        /// <param name="typeName">类型名称（类名或完整名称）</param>
        /// <param name="namespaceHint">命名空间提示（可选）</param>
        /// <returns>组件类型，如果未找到则返回 null</returns>
        private static Type? ResolveComponentType(string typeName, string? namespaceHint = null)
        {
            if (string.IsNullOrEmpty(typeName)) return null;

            // 1. 如果指定了命名空间，先在该命名空间中查找
            if (!string.IsNullOrEmpty(namespaceHint))
            {
                var foundType = FindTypeInNamespace(typeName, namespaceHint);
                if (foundType != null) return foundType;
            }

            // 2. 尝试直接获取类型（完整名称）
            var directType = Type.GetType(typeName);
            if (directType != null && typeof(Component).IsAssignableFrom(directType))
            {
                return directType;
            }

            // 3. 尝试预定义映射
            var type = TryPredefinedMapping(typeName);
            if (type != null) return type;

            // 4. 在默认命名空间中查找
            type = FindInDefaultNamespaces(typeName);
            if (type != null) return type;

            // 5. 扫描所有程序集
            type = ScanAllAssemblies(typeName);
            if (type != null) return type;

            return null;
        }

        /// <summary>
        /// 在指定命名空间中查找类型
        /// </summary>
        private static Type? FindTypeInNamespace(string typeName, string namespaceName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var fullName = $"{namespaceName}.{typeName}";
                    var type = assembly.GetType(fullName);
                    if (type != null && typeof(Component).IsAssignableFrom(type))
                    {
                        return type;
                    }
                }
                catch
                {
                    // 忽略程序集加载错误
                }
            }
            return null;
        }

        /// <summary>
        /// 尝试预定义映射
        /// </summary>
        private static Type? TryPredefinedMapping(string typeName)
        {
            var unityTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Rigidbody", "UnityEngine.Rigidbody, UnityEngine.PhysicsModule" },
                { "Rigidbody2D", "UnityEngine.Rigidbody2D, UnityEngine.Physics2DModule" },
                { "BoxCollider", "UnityEngine.BoxCollider, UnityEngine.PhysicsModule" },
                { "SphereCollider", "UnityEngine.SphereCollider, UnityEngine.PhysicsModule" },
                { "CapsuleCollider", "UnityEngine.CapsuleCollider, UnityEngine.PhysicsModule" },
                { "MeshCollider", "UnityEngine.MeshCollider, UnityEngine.PhysicsModule" },
                { "BoxCollider2D", "UnityEngine.BoxCollider2D, UnityEngine.Physics2DModule" },
                { "CircleCollider2D", "UnityEngine.CircleCollider2D, UnityEngine.Physics2DModule" },
                { "MeshRenderer", "UnityEngine.MeshRenderer, UnityEngine.RendererModule" },
                { "SkinnedMeshRenderer", "UnityEngine.SkinnedMeshRenderer, UnityEngine.RendererModule" },
                { "MeshFilter", "UnityEngine.MeshFilter, UnityEngine.RendererModule" },
                { "AudioSource", "UnityEngine.AudioSource, UnityEngine.AudioModule" },
                { "AudioListener", "UnityEngine.AudioListener, UnityEngine.AudioModule" },
                { "Light", "UnityEngine.Light, UnityEngine.RendererModule" },
                { "Camera", "UnityEngine.Camera, UnityEngine.RendererModule" },
                { "Animator", "UnityEngine.Animator, UnityEngine.AnimationModule" },
                { "Animation", "UnityEngine.Animation, UnityEngine.AnimationModule" },
                { "ParticleSystem", "UnityEngine.ParticleSystem, UnityEngine.ParticleSystemModule" },
                { "Canvas", "UnityEngine.Canvas, UnityEngine.UIModule" },
                { "RectTransform", "UnityEngine.RectTransform, UnityEngine.UIModule" },
                { "Image", "UnityEngine.UI.Image, UnityEngine.UI" },
                // UI 组件优先使用 TextMesh Pro 版本
                { "Text", "TMPro.TextMeshProUGUI, Unity.TextMeshPro" },
                { "TextMeshProUGUI", "TMPro.TextMeshProUGUI, Unity.TextMeshPro" },
                { "TMP_Text", "TMPro.TextMeshProUGUI, Unity.TextMeshPro" },
                { "InputField", "TMPro.TMP_InputField, Unity.TextMeshPro" },
                { "TMP_InputField", "TMPro.TMP_InputField, Unity.TextMeshPro" },
                { "Dropdown", "TMPro.TMP_Dropdown, Unity.TextMeshPro" },
                { "TMP_Dropdown", "TMPro.TMP_Dropdown, Unity.TextMeshPro" },
                { "Button", "UnityEngine.UI.Button, UnityEngine.UI" },
                { "Toggle", "UnityEngine.UI.Toggle, UnityEngine.UI" },
                { "Slider", "UnityEngine.UI.Slider, UnityEngine.UI" },
                { "Scrollbar", "UnityEngine.UI.Scrollbar, UnityEngine.UI" },
                { "ScrollRect", "UnityEngine.UI.ScrollRect, UnityEngine.UI" },
                { "NavMeshAgent", "UnityEngine.AI.NavMeshAgent, UnityEngine.AIModule" },
                { "NavMeshObstacle", "UnityEngine.AI.NavMeshObstacle, UnityEngine.AIModule" },
                { "TrailRenderer", "UnityEngine.TrailRenderer, UnityEngine.RendererModule" },
                { "LineRenderer", "UnityEngine.LineRenderer, UnityEngine.RendererModule" },
                { "SpriteRenderer", "UnityEngine.SpriteRenderer, UnityEngine.RendererModule" },
                { "CharacterController", "UnityEngine.CharacterController, UnityEngine.PhysicsModule" },
                { "ConfigurableJoint", "UnityEngine.ConfigurableJoint, UnityEngine.PhysicsModule" },
                { "HingeJoint", "UnityEngine.HingeJoint, UnityEngine.PhysicsModule" },
                { "FixedJoint", "UnityEngine.FixedJoint, UnityEngine.PhysicsModule" },
                { "SpringJoint", "UnityEngine.SpringJoint, UnityEngine.PhysicsModule" },
                { "ConstantForce", "UnityEngine.ConstantForce, UnityEngine.PhysicsModule" },
            };

            if (unityTypes.TryGetValue(typeName, out var fullTypeName))
            {
                return Type.GetType(fullTypeName);
            }

            return null;
        }

        /// <summary>
        /// 在默认命名空间中查找类型
        /// </summary>
        private static Type? FindInDefaultNamespaces(string typeName)
        {
            // 默认搜索的命名空间
            var defaultNamespaces = new[]
            {
                "UnityEngine",
                "UnityEngine.UI",
                "TMPro",
                "UnityEngine.AI",
                "UnityEngine.Rendering"
            };

            foreach (var ns in defaultNamespaces)
            {
                var type = FindTypeInNamespace(typeName, ns);
                if (type != null) return type;
            }

            return null;
        }

        /// <summary>
        /// 扫描所有程序集查找类型
        /// </summary>
        private static Type? ScanAllAssemblies(string typeName)
        {
            Type? foundType = null;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    // 优先查找用户脚本所在的程序集
                    var assemblyName = assembly.GetName().Name;
                    if (assemblyName != null &&
                        (assemblyName.StartsWith("Assembly-CSharp") ||
                         assemblyName.StartsWith("Assembly-") ||
                         assemblyName.Contains("Scripts")))
                    {
                        var type = FindTypeInAssembly(assembly, typeName);
                        if (type != null) return type;
                    }
                }
                catch
                {
                    // 忽略程序集加载错误
                }
            }

            // 然后扫描其他程序集
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var type = FindTypeInAssembly(assembly, typeName);
                    if (type != null)
                    {
                        // 优先返回用户脚本
                        if (foundType == null) foundType = type;
                    }
                }
                catch
                {
                    // 忽略程序集加载错误
                }
            }

            return foundType;
        }

        /// <summary>
        /// 在程序集中查找类型
        /// </summary>
        private static Type? FindTypeInAssembly(System.Reflection.Assembly assembly, string typeName)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (type.Name == typeName && typeof(Component).IsAssignableFrom(type))
                {
                    return type;
                }
            }
            return null;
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
    public class LsParams
    {
        public string path = "/";
        public int depth = 1;
        public bool include_inactive = true;
    }

    [Serializable]
    public class CatParams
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
    public class CreateGameObjectParams
    {
        public string name = "GameObject";
        public Vector3Data? position;
        public string? parent_path;
        public List<string>? components;
    }

    [Serializable]
    public class Vector3Data
    {
        public float x = 0f;
        public float y = 0f;
        public float z = 0f;
    }

    [Serializable]
    public class AddComponentParams
    {
        public string path = string.Empty;
        public string component_type = string.Empty;
        public string? component_namespace;
    }

    #endregion
}