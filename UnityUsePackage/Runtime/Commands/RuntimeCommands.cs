#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using UnityUse.Runtime.Commands;
using UnityUse.Runtime.Communication.Protocol;
using UnityUse.Runtime.Models;
using UnityUse.Runtime.Tasks;
using UnityUse.Runtime.Utils;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Models;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UnityUse.Runtime
{
    /// <summary>
    /// Runtime command handlers: ping, list_hierarchy, get_object, find_objects, get_logs, execute_script.
    /// </summary>
    internal static class RuntimeCommands
    {
        // Log ring buffer
        private static readonly List<LogEntry> _logHistory = new();
        private static readonly object _logLock = new();
        private static bool _logInitialized;

        /// <summary>
        /// Register log callback before any scene Awake() to ensure no logs are missed.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoInitialize()
        {
            Initialize();
        }

        /// <summary>
        /// Initialize log collection. Idempotent — safe to call from both
        /// BeforeSceneLoad and Awake().
        /// </summary>
        public static void Initialize()
        {
            if (_logInitialized) return;
            _logInitialized = true;
            Application.logMessageReceived += OnLogMessageReceived;
        }

        public static void RegisterAll(UnityUseCmdHandler handler, UnityUseRuntimeServer server)
        {
            handler.RegisterCommand("ping", _ => HandlePing());
            handler.RegisterCommand("status", HandleStatus);
            handler.RegisterCommand("list_hierarchy", HandleListHierarchy);
            handler.RegisterCommand("get_object", HandleGetObject);
            handler.RegisterCommand("find_objects", HandleFindObjects);
            handler.RegisterCommand("get_logs", HandleGetLogs);
            handler.RegisterCommand("capture_screenshot", HandleCaptureScreenshot);
            handler.RegisterCommand("execute_script", HandleExecuteScript);
            // 内联代码形态：Handler 本就接受 code 参数（DoString 路径），别名直达
            handler.RegisterCommand("execute_code", HandleExecuteScript);
            handler.RegisterCommand("list_addons", AddonCommands.HandleListAddons);
            handler.RegisterCommand("click_ui", InputCommands.ClickUi);
            handler.RegisterCommand("fill_inputfield", InputCommands.FillInputField);
            handler.RegisterCommand("run_usl", Usl.UslCommands.RunUsl);
            handler.RegisterCommand("usl_status", Usl.UslCommands.GetUslStatus);
                    }

        #region ping

        private static object HandlePing()
        {
            return new PingResult
            {
                status = "ok",
                product_name = Application.productName,
                unity_version = Application.unityVersion,
                scene_name = SceneManager.GetActiveScene().name,
                current_scene = SceneManager.GetActiveScene().name,
                is_playing = Application.isPlaying,
                is_editor = false,
                run_in_background = Application.runInBackground,
                log_file_path = Application.consoleLogPath,
                // Runtime Player 的 dataPath 是构建产物路径，非项目源码目录；本地 MCP/CLI 无法据此扫描 addon
                project_path = Application.dataPath
            };
        }

        #endregion

        #region status

        /// <summary>
        /// status 命令（Runtime Player 变体，2026-10-31）：与 Editor 版同名不同构——节集合按
        /// 平台裁剪是正确行为不是缺失。Player 无编译/资产管线（compile/is_updating 整节缺席），
        /// 换来 Player 独有的设备与存活面：platform/device/uptime（重启检测）/focus（移动端
        /// 失焦真挂起）/persistent_data（截图落点）/screen（click_ui 像素基准）。
        /// 三准入纪律与 Editor 版一致：只读、每节独立降级、廉价（无 mtime 重扫描）。
        /// </summary>
        private sealed class StatusTaskParams
        {
            public string? task_id;
            public bool tasks;
        }

        private static object HandleStatus(string? parametersJson)
        {
            if (!string.IsNullOrEmpty(parametersJson))
            {
                StatusTaskParams? selector = null;
                try { selector = JsonConvert.DeserializeObject<StatusTaskParams>(parametersJson!); }
                catch (Exception ex) { return new ErrorResponse { Error = $"Invalid status parameters: {ex.Message}" }; }
                if (selector?.task_id != null && selector.tasks)
                    return new ErrorResponse { Error = "task_id and tasks are mutually exclusive" };
                if (selector?.task_id != null)
                {
                    if (selector.task_id.Length == 0)
                        return new ErrorResponse { Error = "task_id must be non-empty" };
                    var task = TaskRegistry.Get(selector.task_id);
                    return new TaskStatusResult { found = task != null, task = task };
                }
                if (selector?.tasks == true)
                {
                    var tasks = TaskRegistry.ListActiveAndRecent();
                    return new TaskListResult { tasks = tasks, count = tasks.Count };
                }
            }

            var result = new StatusResult
            {
                player = (PingResult)HandlePing(),
                platform = Application.platform.ToString(),
                device_model = SystemInfo.deviceModel,
                device_name = SystemInfo.deviceName,
                operating_system = SystemInfo.operatingSystem,
                uptime_seconds = Math.Round(Time.realtimeSinceStartup, 1),
                is_focused = Application.isFocused,
                persistent_data_path = Application.persistentDataPath,
                screen_resolution = $"{Screen.currentResolution.width}x{Screen.currentResolution.height}",
            };

            try
            {
                result.usl = Usl.UslCommands.GetUslStatus(null) as Usl.UslCommands.InputStatusResult;
            }
            catch (Exception ex)
            {
                result.usl_unavailable = $"usl_status failed: {ex.Message}";
            }

            return result;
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
                    var parsed = JsonConvert.DeserializeObject<LhParams>(parametersJson!);
                    if (parsed != null)
                    {
                        if (!string.IsNullOrEmpty(parsed.path)) path = parsed.path;
                        // depth 语义：负数 = 不限制递归（-1 表示完整层级），0 = 仅根节点自身，正数 = 递归层数
                        depth = parsed.depth < 0 ? int.MaxValue : parsed.depth;
                        includeInactive = parsed.include_inactive;
                        scriptsOnly = parsed.scripts_only;
                        if (parsed.instance_id.HasValue && parsed.instance_id.Value != 0)
                            instanceId = parsed.instance_id;
                    }
                }
                catch { } // 解析失败，使用默认值（与 Editor 侧 GetLogs 同款约定；错键名静默落默认值是既有产品决策）
            }

            var children = new List<GameObjectInfo>();

            // Priority: instance_id > path
            if (instanceId.HasValue)
            {
                var go = SceneSearch.FindObjectByInstanceId(instanceId.Value);
                if (go == null)
                    return new { error = $"Object not found with instance_id: {instanceId.Value}" };

                var info = SceneHierarchy.BuildTree(go, depth, includeInactive, scriptsOnly);
                if (info != null) children.Add(info);

                // 早退(与 Editor 端一致):不返回的话,默认 path="/" 的兜底分支会用
                // 全场景根列表整体覆写 children——instance_id 的结果被静默替换成错误数据
                return new { path, children };
            }
            // scene:Name 不带相对路径 = 浏览该场景的根列表（含 DontDestroyOnLoad 保留名）
            if (SceneAddress.TryParseSceneQualified(path, out var sceneName, out var sceneRel) && sceneRel.Length == 0)
            {
                var roots = new List<GameObject>();
                if (!SceneAddress.TryCollectSceneRoots(sceneName, roots))
                    return new { error = $"Scene not found: '{sceneName}' (loaded scenes + DontDestroyOnLoad are addressable)" };

                foreach (var root in roots)
                {
                    if (!includeInactive && !root.activeInHierarchy) continue;
                    var info = SceneHierarchy.BuildTree(root, depth, includeInactive, scriptsOnly);
                    if (info != null) children.Add(info);
                }
            }
            else if (path == "/" || string.IsNullOrEmpty(path))
            {
                children = SceneHierarchy.ListRootObjects(depth, includeInactive, scriptsOnly);
            }
            else
            {
                // 统一解析器：scene: 限定地址（含 DontDestroyOnLoad）+ 普通路径（含 inactive）
                var go = SceneAddress.Resolve(path);
                if (go == null)
                    return new { error = $"Object not found at path: {path}" };

                if (!includeInactive && !go.activeInHierarchy)
                    return new { error = "Object is inactive" };

                var info = SceneHierarchy.BuildTree(go, depth, includeInactive, scriptsOnly);
                if (info != null) children.Add(info);
            }

            return new { path, children };
        }

        #endregion

        #region get_object

        private static object HandleGetObject(string? parametersJson)
        {
            if (string.IsNullOrEmpty(parametersJson))
                return new { error = "At least one of scene_path, instance_id, or asset_path is required" };

            GetObjParams? parsed;
            try
            {
                parsed = JsonConvert.DeserializeObject<GetObjParams>(parametersJson!);
                if (parsed == null)
                    return new { error = "Invalid parameters" };
            }
            catch
            {
                return new { error = "Invalid parameters JSON" };
            }

            // Priority: asset_path > instance_id > scene_path
            if (parsed.props is { Count: > 0 })
                return new { error = "props filtering is Editor-only (Runtime property collection is text-shaped; " +
                                      "drop --props or read the full dump and filter client-side)" };

            if (!string.IsNullOrEmpty(parsed.asset_path))
                return HandleGetObjectByAsset(parsed.asset_path!);

            if (parsed.instance_id.HasValue && parsed.instance_id.Value != 0)
                return HandleGetObjectById(parsed.instance_id.Value, parsed.children);

            if (!string.IsNullOrEmpty(parsed.scene_path))
                return HandleGetObjectByPath(parsed.scene_path!, parsed.children);

            // Round-3 P3：与 Editor 侧同构——未知键静默丢弃后落到这条泛化报错，给 did-you-mean
            return new { error = "No identifier provided (scene_path, instance_id, or asset_path)" +
                UnityUse.Runtime.Utils.FuzzyHint.LocatorKeyHint(parametersJson) };
        }

        private static object HandleGetObjectByAsset(string assetPath)
        {
            // In Runtime, we can only load from Resources
            var resourcePath = ConvertToResourcePath(assetPath);
            if (resourcePath == null)
                return new { error = $"Asset path '{assetPath}' is outside Resources folder. Runtime only supports Resources-relative paths." };

            // Try loading as GameObject first (Prefab)
            var go = Resources.Load<GameObject>(resourcePath);
            if (go != null)
            {
                var info = BuildGameObjectDetail(go);
                info.asset_path = assetPath;
                info.asset_type = "prefab";
                return info;
            }

            // Try loading as ScriptableObject
            var so = Resources.Load<ScriptableObject>(resourcePath);
            if (so != null)
            {
                return BuildScriptableObjectDetail(so, assetPath);
            }

            // Try loading as any UnityEngine.Object
            var obj = Resources.Load(resourcePath);
            if (obj is GameObject go2)
            {
                var info = BuildGameObjectDetail(go2);
                info.asset_path = assetPath;
                info.asset_type = "prefab";
                return info;
            }
            if (obj is ScriptableObject so2)
            {
                return BuildScriptableObjectDetail(so2, assetPath);
            }

            return new { error = $"Asset not found in Resources at path: {resourcePath}" };
        }

        private static object HandleGetObjectById(int instanceId, bool includeChildren = false)
        {
            var go = SceneSearch.FindObjectByInstanceId(instanceId);
            if (go == null)
                return new { error = $"Object not found with instance_id: {instanceId}" };

            return BuildGameObjectDetail(go, includeChildren);
        }

        private static object HandleGetObjectByPath(string scenePath, bool includeChildren = false)
        {
            // 统一解析器：scene: 限定地址（含 DontDestroyOnLoad）+ 普通路径（含 inactive，比 GameObject.Find 覆盖广）
            var go = SceneAddress.Resolve(scenePath);
            if (go == null)
            {
                // Fallback: search all scenes by name (last segment of path)
                var name = scenePath.Contains('/') ? scenePath.Substring(scenePath.LastIndexOf('/') + 1) : scenePath;
                go = FindGameObjectByName(name);
            }

            if (go == null)
                return new { error = $"Object not found at path: {scenePath}" };

            return BuildGameObjectDetail(go, includeChildren);
        }

        /// <summary>
        /// Build detailed GameObjectInfo (like Editor's GetObjectDetail).
        /// Includes component list, enabled status, and properties.
        /// </summary>
        private static GameObjectInfo BuildGameObjectDetail(GameObject obj, bool includeChildren = false)
        {
            var info = GameObjectInfo.CreateBase(obj);

            // 与 Editor 端同一约定：children=true 填充导航摘要，否则置截断标记
            if (includeChildren && obj.transform.childCount > 0)
                FillChildrenSummary(info, obj);
            else
                info.children_truncated = obj.transform.childCount > 0;

            // 屏幕几何计算字段（附属信息，失败只写 screen_geometry_note 不影响 get_object 成败）
            UiScreenGeom.FillScreenGeometry(info, obj);

            foreach (var comp in obj.GetComponents<Component>())
            {
                if (comp == null)
                {
                    info.components.Add("Missing Script");
                    continue;
                }

                var typeName = comp.GetType().Name;
                info.components.Add(typeName);

                var properties = RuntimeComponentPrinter.GetComponentProperties(comp);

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
                    // 组件级注记（layout_source 等）：不属于任何字段的诊断，与字段列表契约分离
                    note = RuntimeComponentPrinter.GetComponentNote(comp)
                });
            }

            return info;
        }

        /// <summary>children 摘要的 items 上限。</summary>
        private const int MaxChildStubs = 100;

        /// <summary>
        /// 填充子物体导航摘要（Editor 的 get_object 与 Runtime 共用）。Editor 端曾自带一份逐字节
        /// 相同的实现（连 MaxChildStubs 常量也各抄一份），靠注释"与 Editor 端一致"人肉同步——
        /// 数据模型（ChildrenSummary / ChildObjectStub）本就住在 Runtime，实现也只留这一份。
        /// </summary>
        internal static void FillChildrenSummary(GameObjectInfo info, GameObject obj)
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
        /// Build ScriptableObjectInfo with reflected serialized fields.
        /// </summary>
        private static ScriptableObjectInfo BuildScriptableObjectDetail(ScriptableObject so, string assetPath)
        {
            var info = new ScriptableObjectInfo
            {
                instance_id = so.GetInstanceID(),
                name = so.name,
                so_type = so.GetType().FullName,
                asset_path = assetPath,
                asset_type = "scriptable_object"
            };

            var type = so.GetType();
            var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance);
            var count = 0;
            const int maxFields = 50;

            foreach (var field in fields)
            {
                if (ShouldSkipSoField(field.Name)) continue;

                var value = field.GetValue(so);
                info.serialized_fields.Add(new SoField
                {
                    name = field.Name,
                    type = CSharpTypeName(field.FieldType),
                    value = FormatFieldValue(value)
                });

                count++;
                if (count >= maxFields) break;
            }

            return info;
        }

        private static bool ShouldSkipSoField(string name)
        {
            if (name == "m_Script" || name == "script") return true;
            if (name.StartsWith("m_Editor")) return true;
            return false;
        }

        /// <summary>
        /// Convert an asset path to a Resources-relative path (no extension).
        /// Returns null if the path is not under a Resources folder.
        /// </summary>
        private static string? ConvertToResourcePath(string assetPath)
        {
            // Normalize separators
            var path = assetPath.Replace('\\', '/');

            // Remove extension
            var dotIndex = path.LastIndexOf('.');
            if (dotIndex > path.LastIndexOf('/'))
                path = path.Substring(0, dotIndex);

            // If it starts with "Assets/", find the Resources/ segment
            const string assetsPrefix = "Assets/";
            if (path.StartsWith(assetsPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var relativePath = path.Substring(assetsPrefix.Length);
                const string resourcesMarker = "Resources/";
                var idx = relativePath.IndexOf(resourcesMarker, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    // Strip everything up to and including "Resources/"
                    return relativePath.Substring(idx + resourcesMarker.Length);
                }
                // Not under Resources folder
                return null;
            }

            // Already a relative path (no Assets/ prefix) — use as-is
            return path;
        }

        /// <summary>
        /// Find a GameObject by name across all loaded scenes.
        /// </summary>
        private static GameObject? FindGameObjectByName(string name)
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;

                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.name == name) return root;

                    // Search children recursively
                    var found = FindInChildren(root.transform, name);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private static GameObject? FindInChildren(Transform parent, string name)
        {
            foreach (Transform child in parent)
            {
                if (child.name == name) return child.gameObject;
                var found = FindInChildren(child, name);
                if (found != null) return found;
            }
            return null;
        }

        #endregion

        #region find_objects

        private static object HandleFindObjects(string? parametersJson)
        {
            if (string.IsNullOrEmpty(parametersJson))
                return new { error = "At least 'query' or 'type' parameter is required" };

            FindParams? parsed;
            try
            {
                parsed = JsonConvert.DeserializeObject<FindParams>(parametersJson!);
                if (parsed == null)
                    return new { error = "Invalid parameters" };
            }
            catch
            {
                return new { error = "Invalid parameters JSON" };
            }

            if (string.IsNullOrEmpty(parsed.query) && string.IsNullOrEmpty(parsed.type))
                return new { error = "At least 'query' or 'type' is required" };

            var maxResults = parsed.max_results > 0 ? parsed.max_results : 100;
            var includeInactive = parsed.include_inactive;
            var query = parsed.query ?? string.Empty;

            // Compile regex if requested
            Regex? regex = null;
            if (parsed.use_regex && !string.IsNullOrEmpty(query))
            {
                try { regex = new Regex(query, RegexOptions.IgnoreCase); }
                catch { return new { error = $"Invalid regex pattern: {query}" }; }
            }

            // Resolve component type
            Type? componentType = null;
            if (!string.IsNullOrEmpty(parsed.type))
            {
                componentType = SceneSearch.FindComponentType(parsed.type!);
                if (componentType == null)
                    return new { error = $"Component type not found: {parsed.type}" };
            }

            var results = new List<GameObjectInfo>();
            var count = 0;

            // Determine search roots
            if (parsed.instance_id.HasValue && parsed.instance_id.Value != 0)
            {
                // Search from specific object by instance ID
                var root = SceneSearch.FindObjectByInstanceId(parsed.instance_id.Value);
                if (root == null)
                    return new { error = $"Object not found with instance_id: {parsed.instance_id.Value}" };

                SceneSearch.SearchRecursive(root, query, regex, componentType, includeInactive, maxResults, results, ref count);
            }
            else if (!string.IsNullOrEmpty(parsed.path))
            {
                // Search from specific path（统一解析器：scene: 限定地址 + 普通路径含 inactive）
                var root = SceneAddress.Resolve(parsed.path!);
                if (root == null)
                    return new { error = $"Object not found at path: {parsed.path}" };

                SceneSearch.SearchRecursive(root, query, regex, componentType, includeInactive, maxResults, results, ref count);
            }
            else
            {
                // Search all loaded scenes
                for (var i = 0; i < SceneManager.sceneCount && count < maxResults; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.isLoaded) continue;

                    foreach (var root in scene.GetRootGameObjects())
                    {
                        SceneSearch.SearchRecursive(root, query, regex, componentType, includeInactive, maxResults, results, ref count);
                        if (count >= maxResults) break;
                    }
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

            var totalFound = count;
            return new
            {
                query = query,
                results = results,
                count = results.Count,
                truncated = totalFound >= maxResults
            };
        }

        #endregion

        #region get_logs

        private static object HandleGetLogs(string? parametersJson)
        {
            if (!GetLogsCore.TryPrepare(parametersJson, out var count, out var requestedCount, out var level,
                    out var sinceTime, out var filterByTime, out var filterRegex, out var excludeRegex, out var error))
                return new { success = false, error };

            try
            {
                List<LogEntry> logs;
                int totalMatches;
                lock (_logLock)
                {
                    GetLogsCore.Filter(_logHistory, count, level, sinceTime, filterByTime, filterRegex, excludeRegex, out logs, out totalMatches);
                    // newest-first（2026-10-29 与 Editor 侧同步翻转——两连接形态下顺序必须一致）
                    // 需要正序：每条带时间戳，--json 下 jq '.result.logs |= reverse' 复原
                }

                return new
                {
                    success = true,
                    logs = logs,
                    count = logs.Count,
                    requested_count = requestedCount,
                    total_matches = totalMatches,
                    truncated = totalMatches > logs.Count
                };
            }
            catch (Exception ex)
            {
                return new { success = false, error = ex.Message };
            }
        }


        private static void OnLogMessageReceived(string condition, string stackTrace, LogType type)
        {
            lock (_logLock)
            {
                var entry = new LogEntry
                {
                    timestamp = DateTime.Now.ToString("o"),
                    level = type.ToString(),
                    message = condition
                };

                if (type == LogType.Error || type == LogType.Exception)
                    entry.stack_trace = stackTrace;

                _logHistory.Add(entry);

                // 4000 与 Editor 侧环上限对齐（2026-10-29 评测：1000 会被测试框架输出单轮刷爆）
                while (_logHistory.Count > 4000)
                    _logHistory.RemoveAt(0);
            }
        }

        #endregion

        #region capture_screenshot

        private static object HandleCaptureScreenshot(string? parametersJson)
        {
            string? outputPath = null;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var parsed = JsonConvert.DeserializeObject<ScreenshotParams>(parametersJson!);
                    if (parsed != null)
                        outputPath = parsed.output_path;
                }
                catch { } // 解析失败，使用默认值（与 Editor 侧 GetLogs 同款约定；错键名静默落默认值是既有产品决策）
            }

            // Determine output path
            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = Path.Combine(Application.temporaryCachePath,
                    $"screenshot_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
            }
            else if (!Path.IsPathRooted(outputPath))
            {
                outputPath = Path.Combine(Application.temporaryCachePath, outputPath);
            }

            // 归一化链后必非空（默认生成或拼上缓存根）。提升为非空局部供尾段使用：
            // 宿主项目的 API profile 缺 NotNullWhen 契约时 IsNullOrEmpty 窄化不可靠，
            // 逐处 null-forgiving 是打地鼠
            var capturePath = outputPath!;

            if (RuntimeScreenshotWatcher.HasActivePath(capturePath))
            {
                return new RuntimeScreenshotResult
                {
                    success = false,
                    error = "A capture for this output_path is already in flight; wait for its task or choose another path."
                };
            }

            // Ensure directory exists
            var dir = Path.GetDirectoryName(capturePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            try
            {
                if (File.Exists(capturePath)) File.Delete(capturePath);
            }
            catch (Exception ex)
            {
                return new RuntimeScreenshotResult
                {
                    success = false,
                    error = $"Cannot replace the existing screenshot file: {ex.Message}"
                };
            }

            var taskId = TaskRegistry.Schedule("capture_screenshot");
            TaskRegistry.Start(taskId);
            try
            {
                // ScreenCapture.CaptureScreenshot writes asynchronously at end of frame
                ScreenCapture.CaptureScreenshot(capturePath);
                RuntimeScreenshotWatcher.Begin(taskId, capturePath);
                return new RuntimeScreenshotResult
                {
                    success = true,
                    task_id = taskId,
                    status = TaskRegistry.StatusWorking,
                    completion_marker = $"task completed id={taskId}",
                    file_path = capturePath,
                    file_location = "unity_instance",
                    message = "Screenshot scheduled for the next rendered frame; wait for task completed or query status(task_id)."
                };
            }
            catch (Exception ex)
            {
                TaskRegistry.Complete(taskId, TaskRegistry.StatusFailed,
                    new { file_path = capturePath }, "capture_failed", ex.Message);
                return new RuntimeScreenshotResult { success = false, task_id = taskId, error = ex.Message };
            }
        }

        [Serializable]
        private sealed class RuntimeScreenshotResult
        {
            public bool success;
            public string task_id = "";
            public string status = "";
            public string completion_marker = "";
            public string? file_path;
            public string file_location = "unity_instance";
            public string? message;
            public string? error;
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
                    var parsed = JsonConvert.DeserializeObject<ExecParams>(parametersJson!);
                    if (parsed != null)
                    {
                        scriptPath = parsed.script_path;
                        contextObjectPath = parsed.context_object_path;
                        args = parsed.args;
                        code = parsed.code;
                    }
                }
                catch { } // 解析失败，使用默认值（与 Editor 侧 GetLogs 同款约定；错键名静默落默认值是既有产品决策）
            }

            ScriptResult result;

            if (!string.IsNullOrEmpty(code))
            {
                result = ScriptRunner.DoString(code, args, contextObjectPath);
            }
            else if (!string.IsNullOrEmpty(scriptPath))
            {
                result = ScriptRunner.DoFile(scriptPath, args, contextObjectPath);
            }
            else
            {
                return new ErrorResponse { Error = "script_path or code is required" };
            }

            return new
            {
                success = result.success,
                // 键名与 Editor 端对齐(Editor 用 data):CLI/MCP 消费方只找 result.data,
                // 此前 Runtime 用 result 会导致连到 Player 时输出/返回值静默不显示
                data = result.result,
                // NU-115：Player 侧 execute 响应此前完全丢弃 hints——与 Editor 对齐顶层携带
                llm_hints = result.llm_hints,
                errors = result.error != null ? new[]
                {
                    new
                    {
                        line = result.error.line,
                        column = result.error.column,
                        message = result.error.message,
                        code = result.error.code,
                        stack_trace = result.error.stack_trace,
                        variable_dump = result.error.variable_dump
                    }
                } : null
            };
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Format a C# type name for display (handles generics and arrays).
        /// </summary>
        private static string CSharpTypeName(Type type)
        {
            if (type.IsGenericType)
            {
                var name = type.Name.Split('`')[0];
                var genArgs = type.GetGenericArguments();
                return $"{name}<{string.Join(", ", genArgs.Select(CSharpTypeName))}>";
            }
            if (type.IsArray)
            {
                var elementType = type.GetElementType();
                return elementType != null ? $"{CSharpTypeName(elementType)}[]" : "Array";
            }
            return type.Name;
        }

        /// <summary>
        /// Format a reflected field value to a readable string.
        /// </summary>
        private static string FormatFieldValue(object? value)
        {
            if (value == null) return "null";

            return value switch
            {
                bool b => b ? "true" : "false",
                int i => i.ToString(),
                long l => l.ToString(),
                float f => f.ToString("F2"),
                double d => d.ToString("F2"),
                string s => s,
                Color c => c.ToString(),
                Vector2 v2 => v2.ToString(),
                Vector3 v3 => v3.ToString(),
                Vector4 v4 => v4.ToString(),
                Vector2Int v2i => v2i.ToString(),
                Vector3Int v3i => v3i.ToString(),
                Quaternion q => q.ToString(),
                Rect r => r.ToString(),
                Bounds b => b.ToString(),
                UnityEngine.Object obj => $"{obj.name} ({obj.GetType().Name})",
                _ => value.ToString() ?? "?"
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
            // Runtime（Player）无法检测 prefab 实例（无 UnityEditor.PrefabUtility），字段解析但不填充
            public bool include_prefab_info;
        }

        [Serializable]
        private class ExecParams
        {
            public string? script_path;
            public string? context_object_path;
            public Dictionary<string, object>? args;
            public string? code;
        }

        [Serializable]
        private class GetObjParams
        {
            public string? scene_path;
            public int? instance_id;
            public string? asset_path;
            // Runtime（Player）无法检测 prefab 实例（无 UnityEditor.PrefabUtility），字段解析但不填充
            public bool include_prefab_info;
            public bool include_prefab_overrides;
            /// <summary>附带子物体导航摘要（children_summary），与 Editor 行为一致。默认 false。</summary>
            public bool children;
            /// <summary>字段过滤（Editor only）：Runtime 的属性收集是纯文本形态（RuntimeComponentPrinter），
            /// 无结构化条目可滤——显式拒绝而不是静默忽略，避免 agent 误以为过滤生效。</summary>
            public List<string>? props;
        }

        [Serializable]
        private class FindParams
        {
            public string query = string.Empty;
            public bool use_regex;
            public string? type;
            public bool include_inactive = true;
            public int max_results = 100;
            public string? path;
            public int? instance_id;
        }

        [Serializable]
                /// <summary>
        /// get_logs 的共享管线。Editor 的 LogCommands.GetLogs 与本文件 HandleGetLogs 曾各写一份
        /// ~90 行逐行同构的实现，靠注释互相提醒"与另一侧一致"。这里集中纯逻辑：参数解析 +
        /// 500 钳制、filter/exclude 正则编译、since ISO-8601 校验、过滤阶梯（最新优先遍历、
        /// 级别/时间/正则/排除、total_matches 扫满缓冲区）。两端的锁、存储与返回形状各自保留
        /// （Editor 强类型 GetLogsResult 含 frame 字段，Runtime 匿名对象），只有逻辑在此。
        /// </summary>
        internal static class GetLogsCore
        {
            /// <summary>
            /// 锚名解析（NU-84）：Editor 侧注册（LogCommands 静态构造——"reload" → 最近一次
            /// 域边界时间戳，SessionState 持久）；Player 不注册，锚名走定向错误（Player 无
            /// 域重载概念，静默降级为不过滤会破坏轮询切分契约）。返回 null = 锚不可解析。
            /// </summary>
            internal static Func<string, DateTime?>? SinceAnchorResolver;

            public static bool TryPrepare(string? parametersJson,
                out int count, out int requestedCount, out string level,
                out DateTime sinceTime, out bool filterByTime,
                out Regex? filterRegex, out Regex? excludeRegex, out string? error)
            {
                count = 50;
                requestedCount = 50;
                level = "all";
                error = null;
                filterRegex = null;
                excludeRegex = null;
                sinceTime = DateTime.MinValue;
                filterByTime = false;
                string? since = null, filter = null, exclude = null;

                if (!string.IsNullOrEmpty(parametersJson))
                {
                    try
                    {
                        var parsed = JsonConvert.DeserializeObject<GetLogsParams>(parametersJson!);
                        if (parsed != null)
                        {
                            if (parsed.count > 0)
                            {
                                requestedCount = parsed.count;
                                // 钳制上限 500：requested_count 回显原始请求，让调用方能看出返回被削减
                                count = Math.Min(parsed.count, 500);
                            }
                            if (!string.IsNullOrEmpty(parsed.level)) level = parsed.level;
                            if (!string.IsNullOrEmpty(parsed.since)) since = parsed.since;
                            if (!string.IsNullOrEmpty(parsed.filter)) filter = parsed.filter;
                            if (!string.IsNullOrEmpty(parsed.exclude)) exclude = parsed.exclude;
                        }
                    }
                    catch { } // 解析失败，使用默认值（错键名静默落默认值是既有产品决策）
                }

                if (!string.IsNullOrEmpty(filter))
                {
                    try { filterRegex = new Regex(filter, RegexOptions.IgnoreCase); }
                    catch (ArgumentException) { error = $"Invalid regex pattern: {filter}"; return false; }
                }

                // exclude：排除正则（用于过滤掉 "There are 2 audio listeners" 这类每帧重复的噪声日志）
                if (!string.IsNullOrEmpty(exclude))
                {
                    try { excludeRegex = new Regex(exclude, RegexOptions.IgnoreCase); }
                    catch (ArgumentException) { error = $"Invalid exclude regex pattern: {exclude}"; return false; }
                }

                // since：ISO 8601 时间戳，或锚名 "reload"（NU-84，Editor 专属——最近一次
                // 域边界之后）。解析失败按协议错误返回——静默跳过时间过滤会让
                // stub+marker 轮询方(run_tests/scan_test)拿到上一轮的同名 marker 当本轮结果
                sinceTime = DateTime.MinValue;
                filterByTime = !string.IsNullOrEmpty(since);
                if (filterByTime)
                {
                    if (since == "reload")
                    {
                        var resolved = SinceAnchorResolver?.Invoke(since);
                        if (resolved == null)
                        {
                            error = "since 'reload' anchor is Editor-only (the Player has no domain reloads) — " +
                                    "pass an ISO 8601 timestamp instead";
                            return false;
                        }
                        sinceTime = resolved.Value;
                    }
                    else if (!DateTime.TryParse(since, out sinceTime))
                    {
                        error = $"Invalid since timestamp: '{since}' (expected ISO 8601, e.g. 2026-01-01T12:00:00.1234567+08:00, or the anchor 'reload')";
                        return false;
                    }
                }
                return true;
            }

            /// <summary>
            /// 级别匹配（NU-143）：error 归并 Unity Console 计入错误数的全部三类
            /// （Error / Exception / Assert——Console 红色计数与 execute_script 的
            /// CaptureUnityLog 同一语义），warning/log 各自单类，assert/exception 是
            /// 可单独取的精确级别，其他值保持字面精确匹配（无校验是既有产品决策）。
            /// Editor 与 Runtime 两条 get_logs / await_log 共用此一处。
            /// </summary>
            public static bool LevelMatches(string entryLevel, string requestedLevel)
            {
                switch (requestedLevel.ToLowerInvariant())
                {
                    case "all": return true;
                    case "error":
                        return entryLevel is "Error" or "Exception" or "Assert";
                    case "warning": return entryLevel == "Warning";
                    case "log": return entryLevel == "Log";
                    default:
                        return entryLevel.Equals(requestedLevel, StringComparison.OrdinalIgnoreCase);
                }
            }

            /// <summary>过滤阶梯。在调用方的锁内调用（history 由调用方持有）。
            /// TEntry 协变入参让 Editor 的带 frame 子类列表与 Runtime 基类列表共用同一阶梯。</summary>
            public static void Filter<TEntry>(IReadOnlyList<TEntry> history, int count, string level,
                DateTime sinceTime, bool filterByTime, Regex? filterRegex, Regex? excludeRegex,
                out List<TEntry> logs, out int totalMatches) where TEntry : LogEntry
            {
                logs = new List<TEntry>();
                totalMatches = 0;
                for (var i = history.Count - 1; i >= 0; i--)
                {
                    var entry = history[i];

                    // 过滤级别（NU-143：error 归并 Error/Exception/Assert 三类——Console 窗口的
                    // 红色错误计数就是这三类；此前精确匹配让 --level=error 对 Play 里的未捕获
                    // 异常与 Assert 返回 0 条，工具各处推荐的验证配方成了假绿）
                    if (level != "all" && !LevelMatches(entry.level, level))
                        continue;

                    // 过滤时间：只保留 since 之后；时间戳无法解析的条目按"早于 since"处理
                    // （宁缺勿旧——旧条目混入会破坏轮询切分契约）
                    if (filterByTime && (!DateTime.TryParse(entry.timestamp, out var entryTime) || entryTime < sinceTime))
                        continue;

                    // 按 regex 过滤消息
                    if (filterRegex != null && !filterRegex.IsMatch(entry.message ?? ""))
                        continue;

                    // 按 exclude regex 排除消息（去噪：每帧重复的 audio listener / event system 警告）
                    if (excludeRegex != null && excludeRegex.IsMatch(entry.message ?? ""))
                        continue;

                    totalMatches++;
                    if (logs.Count < count) logs.Add(entry);
                }
            }
        }

        internal class GetLogsParams
        {
            public int count = 50;
            public string level = "all";
            public string? filter;
            public string? since;
            public string? exclude;
        }

        [Serializable]
        internal class LogEntry
        {
            public string timestamp = null!;
            public string level = null!;
            public string message = null!;
            public string? stack_trace;
        }

        [Serializable]
        private class ScreenshotParams
        {
            public string? output_path;
        }

        #endregion
    }

    /// <summary>
    /// status 命令的 Player 变体载荷（Newtonsoft 物理字段名）。与 Editor 版同名不同构：
    /// 身份节键名是 "player"（Editor 是 "editor"），无 compile/is_updating/is_paused 节
    /// （Player 无编译/资产管线——缺席是正确行为），多设备/存活面（platform/device/
    /// uptime/focus/persistent_data/screen）。usl 节与 Editor 同源透传。
    /// </summary>
    [Serializable]
    internal class StatusResult
    {
        public bool success = true;

        /// <summary>身份节：Runtime ping 直通（product/unity/scene/build path/log/run_in_background）。重入锚用信封级 timestamp。</summary>
        public PingResult player = new();

        /// <summary>设备与存活面（Player 独有）：真机矩阵的身份锚 + 崩溃/重启检测 + 移动端挂起态。</summary>
        public string platform = "";
        public string device_model = "";
        public string device_name = "";
        public string operating_system = "";
        public double uptime_seconds;
        public bool is_focused;
        public string persistent_data_path = "";
        public string screen_resolution = "";

        /// <summary>USL 节（实验层）：usl_status 同源透传；异常时 null + usl_unavailable 说明。</summary>
        public Usl.UslCommands.InputStatusResult? usl;
        public string? usl_unavailable;
    }
}
