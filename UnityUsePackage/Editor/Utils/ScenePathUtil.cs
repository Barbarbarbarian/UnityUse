#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityUse.Runtime.Utils;

namespace UnityUse.Editor
{
    /// <summary>
    /// 场景路径工具类。路径解析/生成统一委托给共享层 <see cref="SceneAddress"/>
    /// （scene: 限定地址、DontDestroyOnLoad 场景覆盖、未知 scheme 报错均在那里实现）。
    /// </summary>
    internal static class ScenePathUtil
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
        /// 根据场景路径获取 GameObject（包括非活动物体）。
        /// 支持 "scene:&lt;场景名&gt;/&lt;相对路径&gt;" 限定地址（含 DontDestroyOnLoad 保留名）；
        /// 普通路径语义不变；未知 scheme（如 asset:）抛出带指引的异常。
        /// </summary>
        /// <param name="path">场景路径，如 "Parent/Child"、"scene:DontDestroyOnLoad/Parent/Child"</param>
        /// <returns>GameObject，未找到返回 null</returns>
        public static GameObject? GetGameObject(string path)
        {
            return SceneAddress.Resolve(path);
        }

        /// <summary>
        /// 获取 GameObject 的场景路径
        /// </summary>
        /// <param name="obj">GameObject</param>
        /// <returns>场景路径，如 "/Parent/Child"；DDOL 场景对象为 "scene:DontDestroyOnLoad/Parent/Child"</returns>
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
        /// <returns>场景路径，如 "/Parent/Child"；DDOL 场景对象为 "scene:DontDestroyOnLoad/Parent/Child"</returns>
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
            return SceneAddress.Qualify(transform.gameObject, path);
        }
    }
}
