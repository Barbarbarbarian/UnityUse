using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityUse.Runtime.Commands;
using UnityUse.Runtime.Communication.Protocol;
using UnityUse.Runtime.Models;
using UnityUse.Runtime.Utils;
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

                var info = SceneHierarchy.BuildTree(go, depth, includeInactive, scriptsOnly);
                if (info != null) children.Add(info);
            }
            else if (path == "/" || string.IsNullOrEmpty(path))
            {
                children = SceneHierarchy.ListRootObjects(depth, includeInactive, scriptsOnly);
            }
            else
            {
                var go = GameObject.Find(path);
                if (go == null)
                    return new { error = $"Object not found at path: {path}" };

                if (!includeInactive && !go.activeInHierarchy)
                    return new { error = "Object is inactive" };

                var info = SceneHierarchy.BuildTree(go, depth, includeInactive, scriptsOnly);
                if (info != null) children.Add(info);
            }

            return new { path, children };
        }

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
