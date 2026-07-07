using System;
using System.Collections.Generic;
using UnityUse.Runtime.Commands;
using UnityUse.Runtime.Communication.Protocol;
using UnityUse.Runtime.Communication;
using UnityEngine;

namespace UnityUse.Runtime
{
    /// <summary>
    /// 运行时管道服务端 MonoBehaviour（单例）。
    /// 挂载到场景中任意 GameObject 上，在 Awake 时启动命名管道监听。
    /// 跨场景持久化（DontDestroyOnLoad），重复挂载自动销毁。
    ///
    /// Editor 模式下默认不启动（Editor 已有 UnityUseService 处理命令），
    /// 可通过 _startInEditor = true 强制开启（仅调试用）。
    ///
    /// 管道路径：unity_use_runtime_&lt;Application.productName&gt;
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class UnityUseRuntimeServer : MonoBehaviour
    {
        /// <summary>单例引用</summary>
        public static UnityUseRuntimeServer Instance { get; private set; }

        /// <summary>是否在 Awake 时自动启动（默认 true）</summary>
        [SerializeField] private bool _autoStart = true;

        /// <summary>是否在 Editor 模式下也启动（默认 false，避免与 UnityUseService 冲突）</summary>
        [SerializeField] private bool _startInEditor = false;

        /// <summary>自定义管道路径（留空则使用默认）</summary>
        [SerializeField] private string _pipeNameOverride;

        private INamedPipeServer? _pipeServer;
        private UnityUseCmdHandler? _commandHandler;
        private string? _pipeName;

        private void Awake()
        {
            // 单例：重复实例自动销毁
            if (Instance != null)
            {
                Debug.LogWarning("[UnityUseRuntime] Duplicate instance detected, destroying...");
                Destroy(gameObject);
                return;
            }

#if UNITY_EDITOR
            // Editor 模式默认不启动，除非显式开启
            if (!_startInEditor)
            {
                Debug.Log("[UnityUseRuntime] Skipping start in Editor mode (use UnityUseService instead). Set _startInEditor=true to override.");
                Destroy(gameObject);
                return;
            }
#endif

            if (!_autoStart) return;

            Instance = this;
            DontDestroyOnLoad(gameObject);

            // 确保后台运行时游戏循环不暂停，否则管道消息无法处理导致客户端超时
            // 对调试/巡检场景，这是合理代价（性能影响极小）
            if (!Application.runInBackground)
            {
                Application.runInBackground = true;
                Debug.Log("[UnityUseRuntime] Enabled runInBackground to keep pipe server responsive.");
            }

            _pipeName = string.IsNullOrEmpty(_pipeNameOverride)
                ? $"unity_use_runtime_{SanitizePipeName(Application.productName)}"
                : _pipeNameOverride;

            _commandHandler = new UnityUseCmdHandler();
            RegisterCommands(_commandHandler);

            _pipeServer = new NamedPipeServer(_pipeName);
            _pipeServer.OnMessageReceived += OnMessageReceived;
            _pipeServer.Start();

            Debug.Log($"[UnityUseRuntime] Pipe server started: {_pipeName}");
        }

        private void Update()
        {
            RuntimeThreadDispatcher.ProcessQueue();
        }

        private void OnApplicationQuit()
        {
            _pipeServer?.Stop();
            RuntimeThreadDispatcher.ClearQueue();
        }

        private void OnDestroy()
        {
            _pipeServer?.Stop();
            RuntimeThreadDispatcher.ClearQueue();

            if (Instance == this)
                Instance = null;
        }

        /// <summary>
        /// 注册 Runtime 可用的命令。子类可重写以添加自定义命令。
        /// </summary>
        protected virtual void RegisterCommands(UnityUseCmdHandler handler)
        {
            RuntimeCommands.RegisterAll(handler, this);
        }

        /// <summary>
        /// 收到客户端消息时回调（已在主线程）
        /// </summary>
        protected virtual void OnMessageReceived(string message)
        {
            if (_commandHandler == null) return;

            try
            {
                var response = _commandHandler.Handle(message);
                _pipeServer?.SendMessage(response);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[UnityUseRuntime] Command error: {ex}");
                try
                {
                    var errorJson = Newtonsoft.Json.JsonConvert.SerializeObject(
                        new ErrorResponse { Error = $"Internal error: {ex.Message}" });
                    _pipeServer?.SendMessage(errorJson);
                }
                catch { }
            }
        }

        private static string SanitizePipeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "unknown";
            var sb = new System.Text.StringBuilder(name.Length);
            foreach (var c in name)
            {
                if (char.IsLetterOrDigit(c) || c == '_')
                    sb.Append(c);
                else
                    sb.Append('_');
            }
            return sb.ToString().ToLowerInvariant();
        }
    }
}
