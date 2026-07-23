#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityUse.Editor.Commands;
using UnityUse.Runtime.Commands;
using UnityUse.Runtime.Communication;
using UnityUse.Runtime.Communication.Protocol;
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
        /// 生成命名管道名称
        /// </summary>
        private static string GeneratePipeName()
        {
            var projectPath = Directory.GetParent(Application.dataPath)?.FullName ?? "Unknown";
            var projectName = Path.GetFileName(projectPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var safeName = SanitizeName(projectName);

            // NamedPipeServerStream 只需要管道名称本身，不需要路径前缀
            return $"unity_use_{safeName}";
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

            // 调试命令
            _commandHandler.RegisterCommand("debug_start", DebugCommands.Start);
            _commandHandler.RegisterCommand("debug_step", DebugCommands.Step);
            _commandHandler.RegisterCommand("debug_continue", DebugCommands.Continue);
            _commandHandler.RegisterCommand("debug_stop", DebugCommands.Stop);
            _commandHandler.RegisterCommand("debug_set_breakpoints", DebugCommands.SetBreakpoints);
            _commandHandler.RegisterCommand("debug_get_state", DebugCommands.GetState);

            // 截图命令
            _commandHandler.RegisterCommand("capture_screenshot", ScreenshotCommands.CaptureScreenshot);

            // 资产刷新（触发 Unity 重新编译）
            _commandHandler.RegisterCommand("refresh_assets", SceneCommands.RefreshAssets);

            // Addon 命令已移至 MCP Server 端
        }

        private object HandlePing(string? parametersJson)
        {
            return new PingResult
            {
                status = "ok",
                timestamp = DateTime.UtcNow.ToString("o"),
                unity_version = Application.unityVersion,
                render_pipeline = GetRenderPipelineName(),
                current_scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().name,
                is_playing = EditorApplication.isPlaying,
                is_editor = true,
                log_file_path = Application.consoleLogPath,
                project_path = Directory.GetParent(Application.dataPath)?.FullName ?? ""
            };
        }

        private static string GetRenderPipelineName()
        {
            var rp = GraphicsSettings.currentRenderPipeline;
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

            // OnMessageReceived 已经由 MainThreadDispatcher 调度到主线程，无需再次调度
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