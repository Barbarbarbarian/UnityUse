using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEngine;

namespace UnityMcp.Editor
{
    /// <summary>
    /// MCP 服务管理器（单例），负责命名管道服务的生命周期管理
    /// </summary>
    public class McpService
    {
        private const string LogPrefix = "[UnityMCP]";

        private static McpService? _instance;
        public static McpService Instance => _instance ??= new McpService();

        /// <summary>
        /// 命名管道名称
        /// </summary>
        public string PipeName { get; }

        /// <summary>
        /// 服务是否运行中
        /// </summary>
        public bool IsRunning => _pipeServer?.IsRunning ?? false;

        /// <summary>
        /// MCP Server 是否已连接
        /// </summary>
        public bool IsConnected => _pipeServer?.IsConnected ?? false;

        private INamedPipeServer? _pipeServer;
        private CommandHandler? _commandHandler;

        // 事件
        public event Action? OnServiceStarted;
        public event Action? OnServiceStopped;
        public event Action? OnClientConnected;
        public event Action? OnClientDisconnected;
        public event Action<string>? OnMessageReceived;
        public event Action<string>? OnMessageSent;

        private McpService()
        {
            PipeName = GeneratePipeName();
            InitializeCommandHandler();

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

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return $@"\\.\pipe\unity_mcp_{safeName}";
            }
            else
            {
                return $"/tmp/unity_mcp_{safeName}";
            }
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

        private void InitializeCommandHandler()
        {
            _commandHandler = new CommandHandler();

            // 注册命令
            _commandHandler.RegisterCommand("ping", HandlePing);
            // TODO: 注册更多命令
        }

        private object HandlePing(object? parameters)
        {
            return new { status = "ok", timestamp = DateTime.UtcNow.ToString("o") };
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
                Debug.Log($"{LogPrefix} Client connected");
                OnClientConnected?.Invoke();
            };

            _pipeServer.OnDisconnected += () =>
            {
                Debug.Log($"{LogPrefix} Client disconnected");
                OnClientDisconnected?.Invoke();
            };

            _pipeServer.OnMessageReceived += (message) =>
            {
                Debug.Log($"{LogPrefix} Received: {message}");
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

            // 在主线程执行
            EditorApplication.delayCall += () =>
            {
                var response = _commandHandler.Handle(message);
                SendMessage(response);
            };
        }

        private void SendMessage(string message)
        {
            if (_pipeServer == null || !_pipeServer.IsConnected) return;

            _pipeServer.SendMessage(message);
            Debug.Log($"{LogPrefix} Sent: {message}");
            OnMessageSent?.Invoke(message);
        }
    }
}