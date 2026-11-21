#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityUse.Runtime.Models;

namespace UnityUse.Runtime.Utils
{
    /// <summary>
    /// Scene 层级遍历工具。Editor/Runtime 共用——从根节点递归构建 GameObjectInfo 树。
    /// </summary>
    internal static class SceneHierarchy
    {
        /// <summary>
        /// 从指定根节点递归构建层级树。
        /// </summary>
        /// <param name="root">根 GameObject</param>
        /// <param name="depth">递归深度（0=仅根节点自身，1=含一层子节点）</param>
        /// <param name="includeInactive">是否包含非活跃物体</param>
        /// <param name="scriptsOnly">是否只包含 MonoBehaviour 脚本（启用后非脚本组件不输出）</param>
        /// <returns>根节点的 GameObjectInfo（含 children 递归结构），scriptsOnly 剪枝后可能返回 null</returns>
        public static GameObjectInfo? BuildTree(GameObject root, int depth, bool includeInactive, bool scriptsOnly)
        {
            return BuildNode(root, depth, includeInactive, scriptsOnly, new HashSet<Transform>());
        }

        /// <summary>
        /// 获取场景中所有根物体（跨所有加载的场景）的层级树。
        /// </summary>
        public static List<GameObjectInfo> ListRootObjects(int depth, bool includeInactive, bool scriptsOnly)
        {
            var list = new List<GameObjectInfo>();
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (!includeInactive && !root.activeInHierarchy) continue;
                    var info = BuildNode(root, depth, includeInactive, scriptsOnly, new HashSet<Transform>());
                    if (info != null) list.Add(info);
                }
            }
            return list;
        }

        /// <summary>
        /// 获取 GameObject 在场景层级中的路径（如 Parent/Child/Grandchild）。
        /// DontDestroyOnLoad 场景对象返回 scene: 限定形式（如 scene:DontDestroyOnLoad/Enviro 3），
        /// 保证路径可回查（普通路径解析不覆盖该场景）。
        /// </summary>
        public static string GetPath(GameObject go)
        {
            if (go == null) return "";
            var path = go.name;
            var current = go.transform.parent;
            while (current != null)
            {
                path = current.name + "/" + path;
                current = current.parent;
            }
            return SceneAddress.Qualify(go, path);
        }

        private static GameObjectInfo? BuildNode(GameObject obj, int remainingDepth, bool includeInactive, bool scriptsOnly, HashSet<Transform> visited)
        {
            if (!visited.Add(obj.transform)) return null; // 防止循环引用

            var info = new GameObjectInfo
            {
                instance_id = obj.GetInstanceID(),
                name = obj.name,
                path = GetPath(obj),
                scene = obj.scene.IsValid() ? obj.scene.name : "",
                active = obj.activeInHierarchy,
                active_self = obj.activeSelf,
                childCount = obj.transform.childCount,
                tag = obj.tag,
                layer = GameObjectInfo.FormatLayer(obj.layer)
            };

            // 收集组件
            if (scriptsOnly)
            {
                // 只枚举 MonoBehaviour 脚本
                foreach (var mb in obj.GetComponents<MonoBehaviour>())
                {
                    if (mb == null) { info.components.Add("MISSING SCRIPT"); continue; }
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
                    var typeName = comp.GetType().Name;
                    info.components.Add(typeName);

                    // Populate componentDetails with type + enabled (properties left empty for later fill)
                    bool? enabled = null;
                    if (comp is Behaviour behaviour)
                    {
                        enabled = behaviour.enabled;
                    }
                    info.componentDetails.Add(new ComponentDetail
                    {
                        type = typeName,
                        enabled = enabled
                    });
                }
            }

            // 递归子物体
            if (remainingDepth > 0 && obj.transform.childCount > 0)
            {
                var children = new List<GameObjectInfo>();
                foreach (Transform child in obj.transform)
                {
                    if (!includeInactive && !child.gameObject.activeInHierarchy) continue;
                    var childInfo = BuildNode(child.gameObject, remainingDepth - 1, includeInactive, scriptsOnly, visited);
                    if (childInfo != null) children.Add(childInfo);
                }
                if (children.Count > 0) info.children = children;
            }
            else if (obj.transform.childCount > 0)
            {
                // depth 用尽但确有子物体：显式标记截断。不标记时"children 缺席但 childCount > 0"
                // 只可能来自 include_inactive / scripts_only 过滤——消费者据此区分两种成因
                info.children_truncated = true;
            }

            // scriptsOnly 剪枝：无脚本且无子物体则返回 null
            if (scriptsOnly && info.components.Count == 0 && (info.children == null || info.children.Count == 0))
                return null;

            return info;
        }
    }
}
