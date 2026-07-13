#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace UnityUse.Editor
{
    /// <summary>
    /// 场景路径工具类
    /// </summary>
    public static class ScenePathUtil
    {
        /// <summary>
        /// 根据 InstanceId 获取 GameObject
        /// </summary>
        /// <param name="instanceId">Unity InstanceId</param>
        /// <returns>GameObject，未找到返回 null</returns>
        public static GameObject? GetGameObjectById(int instanceId)
        {
            if (instanceId == 0)
            {
                return null;
            }

            var obj = EditorUtility.InstanceIDToObject(instanceId);
            return obj as GameObject;
        }

        /// <summary>
        /// 根据场景路径获取 GameObject（包括非活动物体）
        /// </summary>
        /// <param name="path">场景路径，如 "Parent/Child" 或 "/Parent/Child"</param>
        /// <returns>GameObject，未找到返回 null</returns>
        public static GameObject? GetGameObject(string path)
        {
            if (string.IsNullOrEmpty(path) || path == "/")
            {
                return null;
            }

            // 统一处理：移除前导斜杠
            path = path.TrimStart('/');

            // 解析路径
            var parts = path.Split('/');
            if (parts.Length == 0 || string.IsNullOrEmpty(parts[0]))
            {
                return null;
            }

            // 找到所有同名根物体，尝试匹配完整路径
            var rootName = parts[0];
            var rootObjects = FindAllRootObjects(rootName);

            foreach (var rootObject in rootObjects)
            {
                // 如果只有根物体，直接返回第一个匹配
                if (parts.Length == 1)
                {
                    return rootObject;
                }

                // 尝试遍历子物体路径
                var result = TryResolvePath(rootObject.transform, parts, 1);
                if (result != null)
                {
                    return result;
                }
                // 继续尝试下一个同名根物体
            }

            return null;
        }

        /// <summary>
        /// 尝试从指定 transform 开始解析剩余路径
        /// </summary>
        private static GameObject? TryResolvePath(Transform start, string[] parts, int startIndex)
        {
            var current = start;
            for (var i = startIndex; i < parts.Length; i++)
            {
                var child = current.Find(parts[i]);
                if (child == null)
                {
                    return null;
                }
                current = child;
            }
            return current.gameObject;
        }

        /// <summary>
        /// 获取 GameObject 的场景路径
        /// </summary>
        /// <param name="obj">GameObject</param>
        /// <returns>场景路径，如 "/Parent/Child"</returns>
        public static string GetPath(GameObject obj)
        {
            if (obj == null)
            {
                return "/";
            }

            return GetPath(obj.transform);
        }

        /// <summary>
        /// 获取 Transform 的场景路径
        /// </summary>
        /// <param name="transform">Transform</param>
        /// <returns>场景路径，如 "/Parent/Child"</returns>
        public static string GetPath(Transform transform)
        {
            if (transform == null)
            {
                return "/";
            }

            var path = $"/{transform.name}";
            while (transform.parent != null)
            {
                transform = transform.parent;
                path = $"/{transform.name}{path}";
            }
            return path;
        }

        /// <summary>
        /// 查找所有同名根物体（场景中的顶层物体）
        /// </summary>
        private static List<GameObject> FindAllRootObjects(string name)
        {
            var results = new List<GameObject>();

            // 遍历所有已加载的场景
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;

                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.name == name)
                    {
                        results.Add(root);
                    }
                }
            }

            return results;
        }
    }
}