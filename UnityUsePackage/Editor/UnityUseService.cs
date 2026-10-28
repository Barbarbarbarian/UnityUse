#nullable enable
using System;
using System.IO;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityUse.Editor.Commands;
using UnityUse.Runtime.Commands;
using UnityUse.Runtime.Communication;
using UnityUse.Runtime.Communication.Protocol;
using UnityUse.Runtime.Models;
using UnityUse.ScriptExecutor;

namespace UnityUse.Editor
{
    /// <summary>
    /// UnityUse 服务管理器（单例），负责命名管道服务的生命周期管理和命令分发
    /// </summary>
    public class UnityUseService
    {
        private const string LogPrefix = "[UnityUse]";

        private static UnityUseService? _instance;
        public static UnityUseService Instance => _instance ??= new UnityUseService();

        /// <summary>
        /// 命名管道名称
        /// </summary>
        public string PipeName { get; }

        /// <summary>
        /// 服务是否运行中
        /// </summary>
        public bool IsRunning => _pipeServer?.IsRunning ?? false;

        /// <summary>
        /// 客户端是否已连接（CLI 或 MCP Server）
        /// </summary>
        public bool IsConnected => _pipeServer?.IsConnected ?? false;

        /// <summary>
        /// 是否启用通信日志
        /// </summary>
        public bool EnableCommunicationLogs { get; set; } = false;

        /// <summary>
        /// 是否启用连接日志（短连接模式下建议关闭）
        /// </summary>
        public bool EnableConnectionLogs { get; set; } = false;

        private INamedPipeServer? _pipeServer;
        private UnityUseCmdHandler? _commandHandler;

        // 事件
        public event Action? OnServiceStarted;
        public event Action? OnServiceStopped;
        public event Action? OnClientConnected;
        public event Action? OnClientDisconnected;
        public event Action<string>? OnMessageReceived;
        public event Action<string>? OnMessageSent;

        private UnityUseService()
        {
            PipeName = GeneratePipeName();
            InitializeUnityUseCmdHandler();

            // 自动启动服务
            Start();
        }

        /// <summary>
        /// 生成命名管道名称：unity_use_&lt;基名&gt;_&lt;路径哈希8位&gt;（2026-10-27）。
        /// 哈希从工程完整路径确定性导出——同名工程并开不再互抢单实例管道
        /// （旧方案第二个编辑器反复 "All pipe instances are busy"），且域重载/
        /// 重启不漂移；客户端配置按 project_path 自愈迁移到新名。
        /// </summary>
        private static string GeneratePipeName()
        {
            var projectPath = Directory.GetParent(Application.dataPath)?.FullName ?? "Unknown";
            var projectName = Path.GetFileName(projectPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var safeName = SanitizeName(projectName);

            // NamedPipeServerStream 只需要管道名称本身，不需要路径前缀
            return $"unity_use_{safeName}_{PipeNameHash.Suffix(projectPath)}";
        }

        /// <summary>
        /// 清理名称中的特殊字符
        /// </summary>
        private static string SanitizeName(string name)
        {
            var result = new System.Text.StringBuilder();
            foreach (var c in name)
            {
                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    result.Append(c);
                }
                else
                {
                    result.Append('_');
                }
            }
            return result.ToString().ToLowerInvariant();
        }

        private void InitializeUnityUseCmdHandler()
        {
            _commandHandler = new UnityUseCmdHandler();

            // 注册命令
            _commandHandler.RegisterCommand("ping", HandlePing);

            // 场景命令
            _commandHandler.RegisterCommand("list_hierarchy", SceneCommands.ListHierarchy);
            _commandHandler.RegisterCommand("get_object", SceneCommands.GetObject);
            _commandHandler.RegisterCommand("find_objects", SceneCommands.FindObjects);
            _commandHandler.RegisterCommand("find_references", SceneCommands.FindReferences);

            // 日志命令
            _commandHandler.RegisterCommand("get_logs", LogCommands.GetLogs);

            // 脚本执行命令
            _commandHandler.RegisterCommand("execute_script", ScriptCommands.ExecuteScript);
            _commandHandler.RegisterCommand("execute_code", ScriptCommands.ExecuteCode);

            // 调试命令
            _commandHandler.RegisterCommand("debug_start", DebugCommands.Start);
            _commandHandler.RegisterCommand("debug_step", DebugCommands.Step);
            _commandHandler.RegisterCommand("debug_continue", DebugCommands.Continue);
            _commandHandler.RegisterCommand("debug_stop", DebugCommands.Stop);
            _commandHandler.RegisterCommand("debug_set_breakpoints", DebugCommands.SetBreakpoints);
            _commandHandler.RegisterCommand("debug_get_state", DebugCommands.GetState);

            // 截图命令
            _commandHandler.RegisterCommand("capture_screenshot", ScreenshotCommands.CaptureScreenshot);

            // 模拟输入（分发后端，实现位于 Runtime 程序集，Editor/Player 共用）
            _commandHandler.RegisterCommand("click_ui", Runtime.Commands.InputCommands.ClickUi);
            _commandHandler.RegisterCommand("fill_inputfield", Runtime.Commands.InputCommands.FillInputField);

            // UIS 输入脚本（P1：dispatch 后端 + 帧调度器，单飞三命令）
            _commandHandler.RegisterCommand("run_usl", Usl.UslCommands.RunUsl);
            _commandHandler.RegisterCommand("usl_status", Usl.UslCommands.GetUslStatus);
            _commandHandler.RegisterCommand("usl_abort", Usl.UslCommands.AbortUsl);
            // Play 模式切换（Editor only）
            _commandHandler.RegisterCommand("play_mode", PlayModeCommands.SetPlayMode);

            // 资产刷新（触发 Unity 重新编译）
            _commandHandler.RegisterCommand("refresh_assets", SceneCommands.RefreshAssets);

            // Addon 列表（扫描工程内 .ucmd 插件）
            _commandHandler.RegisterCommand("list_addons", AddonCommands.HandleListAddons);

            // 测试命令
            _commandHandler.RegisterCommand("scan_test", TestCommands.ScanTests);
            _commandHandler.RegisterCommand("run_tests", TestCommands.RunTests);

            // 性能分析（Editor only，只读 Profiler 缓冲；采样时机由人工决定）
            _commandHandler.RegisterCommand("profile_analyze", ProfilerCommands.ProfileAnalyze);

            // Addon 列表命令由 Runtime.AddonCommands 提供（扫描 Assets/+Packages/）
        }

        private object HandlePing(string? parametersJson)
        {
            // 解析可选的 include_addons 参数（pair 时为 true，普通工具调用不传）
            var includeAddons = false;
            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    var parsed = JsonConvert.DeserializeAnonymousType(parametersJson!, new { include_addons = false });
                    if (parsed != null) includeAddons = parsed.include_addons;
                }
                catch { } // 解析失败，使用默认值（与 Editor 侧 GetLogs 同款约定；错键名静默落默认值是既有产品决策）
            }

            var result = new PingResult
            {
                status = "ok",
                timestamp = DateTime.UtcNow.ToString("o"),
                unity_version = Application.unityVersion,
                render_pipeline = GetRenderPipelineName(),
                current_scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().name,
                is_playing = EditorApplication.isPlaying,
                is_editor = true,
                run_in_background = Application.runInBackground,
                editor_interaction_mode = BackgroundRunManager.CurrentModeId,
                log_file_path = Application.consoleLogPath,
                project_path = Directory.GetParent(Application.dataPath)?.FullName ?? ""
            };

            // 包导入形态:Junction/符号链接 = 实时联动源码仓库(变更扫描偶发漏文件,
            // 改完需强制重导入);普通导入 = 源码仓库改动与本编辑器无关
            TryFillPackageLinkInfo(result);

            // include_addons=true 时附加工程内 addon 列表（扫描 Assets/+Packages/，排除测试脚本）
            if (includeAddons)
            {
                try { result.addons = AddonScanner.ScanAddons(null); }
                catch (Exception ex) { Debug.LogWarning($"[UnityUse] ping include_addons scan failed: {ex.Message}"); }
            }

            return result;
        }

        /// <summary>
        /// 填充包导入形态信息:扫描 Packages/ 下各目录的 package.json 定位本包
        /// (PackageManager 的注册表 API 是 internal;junction 名因宿主项目而异,不能猜),
        /// 再以 ReparsePoint 属性判定 Junction/符号链接(Windows 上二者都带该位;
        /// 判不出就如实报 false,不猜测)。
        /// </summary>
        private static void TryFillPackageLinkInfo(PingResult result)
        {
            try
            {
                const string ourPackageId = "com.novaunity.use";
                var packagesRoot = Path.Combine(
                    Directory.GetParent(Application.dataPath)!.FullName, "Packages");
                if (!Directory.Exists(packagesRoot)) return;

                foreach (var dir in new DirectoryInfo(packagesRoot).EnumerateDirectories())
                {
                    var manifest = Path.Combine(dir.FullName, "package.json");
                    if (!File.Exists(manifest)) continue;

                    string name;
                    try
                    {
                        var json = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(manifest));
                        name = json.Value<string>("name") ?? "";
                    }
                    catch { continue; }

                    if (name != ourPackageId) continue;

                    result.package_path = $"Packages/{dir.Name}";
                    result.package_is_link = (dir.Attributes & FileAttributes.ReparsePoint) != 0;
                    return;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UnityUse] package link detection failed: {ex.Message}");
            }
        }

        private static string GetRenderPipelineName()
        {            var rp = GraphicsSettings.currentRenderPipeline;
            if (rp == null) return "Built-in";

            var rpType = rp.GetType().Name;
            if (rpType.Contains("Universal")) return "URP";
            if (rpType.Contains("HD")) return "HDRP";

            return rpType;
        }

        /// <summary>
        /// 启动服务
        /// </summary>
        public void Start()
        {
            if (_pipeServer != null && _pipeServer.IsRunning)
            {
                Debug.LogWarning($"{LogPrefix} Service is already running");
                return;
            }

            // 存在但已停止的服务器（监听任务死亡/异常退出）先彻底停掉再替换——
            // 否则旧任务的残留实例与新服务器会争抢同一管道名（单实例上限）
            if (_pipeServer != null)
            {
                try { _pipeServer.Stop(); } catch { }
                _pipeServer = null;
            }

            _pipeServer = new NamedPipeServer(PipeName);

            // 订阅事件
            _pipeServer.OnConnected += () =>
            {
                if (EnableConnectionLogs)
                {
                    Debug.Log($"{LogPrefix} Client connected");
                }
                OnClientConnected?.Invoke();
            };

            _pipeServer.OnDisconnected += () =>
            {
                if (EnableConnectionLogs)
                {
                    Debug.Log($"{LogPrefix} Client disconnected");
                }
                OnClientDisconnected?.Invoke();
            };

            _pipeServer.OnMessageReceived += (message) =>
            {
                if (EnableCommunicationLogs)
                {
                    Debug.Log($"{LogPrefix} Received: {message}");
                }
                OnMessageReceived?.Invoke(message);
                HandleMessage(message);
            };

            _pipeServer.Start();
            Debug.Log($"{LogPrefix} Service started on {PipeName}");
            OnServiceStarted?.Invoke();
        }

        /// <summary>
        /// 停止服务
        /// </summary>
        public void Stop()
        {
            if (_pipeServer == null || !_pipeServer.IsRunning)
            {
                return;
            }

            _pipeServer.Stop();
            Debug.Log($"{LogPrefix} Service stopped");
            OnServiceStopped?.Invoke();
        }

        /// <summary>
        /// 重启服务
        /// </summary>
        public void Restart()
        {
            Stop();
            Start();
        }

        private void HandleMessage(string message)
        {
            if (_commandHandler == null) return;

            // OnMessageReceived 由 NamedPipeServer 经 RuntimeThreadDispatcher 调度到主线程，无需再次调度
            var response = _commandHandler.Handle(message);
            SendMessage(response);
        }

        private void SendMessage(string message)
        {
            if (_pipeServer == null || !_pipeServer.IsConnected) return;

            _pipeServer.SendMessage(message);
            if (EnableCommunicationLogs)
            {
                Debug.Log($"{LogPrefix} Sent: {message}");
            }
            OnMessageSent?.Invoke(message);
        }
    }
}