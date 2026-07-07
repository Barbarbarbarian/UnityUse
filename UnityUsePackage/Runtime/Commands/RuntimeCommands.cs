using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityUse.Runtime.Commands;
using UnityUse.Runtime.Communication.Protocol;
using UnityUse.Runtime.Models;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Models;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UnityUse.Runtime
{
    /// <summary>
    /// Runtime 可用的命令处理器。注册 ping / list_hierarchy / execute_script。
    /// </summary>
    public static class RuntimeCommands
    {
        public static void RegisterAll(UnityUseCmdHandler handler, UnityUseRuntimeServer server)
        {
            handler.RegisterCommand("ping", _ => HandlePing());
            handler.RegisterCommand("list_hierarchy", HandleListHierarchy);
            handler.RegisterCommand("execute_script", HandleExecuteScript);
        }

        #region ping

        private static object HandlePing()
        {
            return new PingResult
            {
                status = "ok",
                timestamp = DateTime.UtcNow.ToString("o"),
                product_name = Application.productName,
                unity_version = Application.unityVersion,
                scene_name = SceneManager.GetActiveScene().name,
                current_scene = SceneManager.GetActiveScene().name,
                is_playing = Application.isPlaying,
                is_editor = false
            };
        }

        #endregion

        #region list_hierarchy

        private static object HandleListHierarchy(string? parametersJson)
        {
            var path = "/";
            var depth = 1;
            var includeInactive = true;
            var scriptsOnly = false;
            int? instanceId = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var parsed = JsonConvert.DeserializeObject<LhParams>(parametersJson);
                    if (parsed != null)
                    {
                        if (!string.IsNullOrEmpty(parsed.path)) path = parsed.path;
                        if (parsed.depth > 0) depth = parsed.depth;
                        includeInactive = parsed.include_inactive;
                        scriptsOnly = parsed.scripts_only;
                        if (parsed.instance_id.HasValue && parsed.instance_id.Value != 0)
                            instanceId = parsed.instance_id;
                    }
                }
                catch { }
            }

            var children = new List<GameObjectInfo>();

            // 优先级：instance_id > path
            if (instanceId.HasValue)
            {
                var go = FindObjectByInstanceId(instanceId.Value);
                if (go == null)
                    return new { error = $"Object not found with instance_id: {instanceId.Value}" };

                var info = BuildGameObjectInfo(go, depth, includeInactive, scriptsOnly);
                if (info != null) children.Add(info);
            }
            else if (path == "/" || string.IsNullOrEmpty(path))
            {
                // 根层级
                for (var i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.isLoaded) continue;
                    foreach (var root in scene.GetRootGameObjects())
                    {
                        if (!includeInactive && !root.activeInHierarchy) continue;
                        var info = BuildGameObjectInfo(root, depth, includeInactive, scriptsOnly);
                        if (info != null) children.Add(info);
                    }
                }
            }
            else
            {
                // 按路径查找
                var go = GameObject.Find(path);
                if (go == null)
                    return new { error = $"Object not found at path: {path}" };

                if (!includeInactive && !go.activeInHierarchy)
                    return new { error = "Object is inactive" };

                var info = BuildGameObjectInfo(go, depth, includeInactive, scriptsOnly);
                if (info != null) children.Add(info);
            }

            return new { path, children };
        }

        private static GameObjectInfo? BuildGameObjectInfo(GameObject obj, int remainingDepth, bool includeInactive, bool scriptsOnly)
        {
            var info = new GameObjectInfo
            {
                name = obj.name,
                instance_id = obj.GetInstanceID(),
                path = GetGameObjectPath(obj),
                active = obj.activeInHierarchy,
                active_self = obj.activeSelf,
                childCount = obj.transform.childCount,
                tag = obj.tag,
                layer = obj.layer
            };

            // 收集组件
            foreach (var comp in obj.GetComponents<Component>())
            {
                if (comp == null) { info.components.Add("MISSING SCRIPT"); continue; }
                var typeName = comp.GetType().Name;
                if (!scriptsOnly || typeof(MonoBehaviour).IsAssignableFrom(comp.GetType()))
                {
                    info.components.Add(typeName);
                    if (scriptsOnly)
                    {
                        info.componentDetails.Add(new ComponentDetail
                        {
                            type = typeName,
                            enabled = (comp is Behaviour b) ? b.enabled : (bool?)null
                        });
                    }
                }
            }

            // 递归子物体
            if (remainingDepth > 0 && obj.transform.childCount > 0)
            {
                var children = new List<GameObjectInfo>();
                foreach (Transform child in obj.transform)
                {
                    if (!includeInactive && !child.gameObject.activeInHierarchy) continue;
                    var childInfo = BuildGameObjectInfo(child.gameObject, remainingDepth - 1, includeInactive, scriptsOnly);
                    if (childInfo != null) children.Add(childInfo);
                }
                if (children.Count > 0) info.children = children;
            }

            // scriptsOnly 剪枝
            if (scriptsOnly && info.components.Count == 0 && (info.children == null || info.children.Count == 0))
                return null;

            return info;
        }

        private static string GetGameObjectPath(GameObject go)
        {
            if (go == null) return "";
            var path = go.name;
            var current = go.transform.parent;
            while (current != null)
            {
                path = current.name + "/" + path;
                current = current.parent;
            }
            return path;
        }

        /// <summary>
        /// 通过 InstanceID 反查 GameObject（Runtime 无 EditorUtility.InstanceIDToObject）。
        /// 用 FindObjectsByType 全量扫描 + GetInstanceID 比对（首次调用建立缓存）。
        /// </summary>
        private static GameObject? FindObjectByInstanceId(int instanceId)
        {
            var allObjects = Resources.FindObjectsOfTypeAll<GameObject>();
            foreach (var go in allObjects)
            {
                if (go.GetInstanceID() == instanceId)
                    return go;
            }
            return null;
        }

        #endregion

        #region execute_script

        private static object HandleExecuteScript(string? parametersJson)
        {
            string? scriptPath = null;
            string? contextObjectPath = null;
            Dictionary<string, object>? args = null;
            string? code = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var parsed = JsonConvert.DeserializeObject<ExecParams>(parametersJson);
                    if (parsed != null)
                    {
                        scriptPath = parsed.script_path;
                        contextObjectPath = parsed.context_object_path;
                        args = parsed.args;
                        code = parsed.code;
                    }
                }
                catch { }
            }

            ScriptResult result;

            if (!string.IsNullOrEmpty(code))
            {
                // 直接执行代码字符串
                result = ScriptRunner.DoString(code, args, contextObjectPath);
            }
            else if (!string.IsNullOrEmpty(scriptPath))
            {
                // 从文件执行
                result = ScriptRunner.DoFile(scriptPath, args, contextObjectPath);
            }
            else
            {
                return new ErrorResponse { Error = "script_path or code is required" };
            }

            return new
            {
                success = result.success,
                result = result.result,
                error = result.error != null ? new
                {
                    line = result.error.line,
                    column = result.error.column,
                    message = result.error.message,
                    variable_dump = result.error.variable_dump
                } : null
            };
        }

        #endregion

        #region Parameter DTOs

        [Serializable]
        private class LhParams
        {
            public string path = "/";
            public int depth = 1;
            public bool include_inactive = true;
            public bool scripts_only;
            public int? instance_id;
        }

        [Serializable]
        private class ExecParams
        {
            public string? script_path;
            public string? context_object_path;
            public Dictionary<string, object>? args;
            public string? code;
        }

        #endregion
    }
}
