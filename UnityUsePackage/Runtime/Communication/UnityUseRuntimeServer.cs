using System;
using System.Collections.Generic;
using UnityUse.Runtime.Commands;
using UnityUse.Runtime.Communication.Protocol;
using UnityUse.Runtime.Communication;
using UnityEngine;

namespace UnityUse.Runtime
{
    /// <summary>
    /// 运行时管道服务端 MonoBehaviour。
    /// 挂载到场景中任意 GameObject 上，在 Start 时启动命名管道监听。
    /// CLI/MCP 可通过相同的管道协议连接打包后的 Player，执行 ping/list_hierarchy/execute_script 等命令。
    ///
    /// 管道路径：unity_use_runtime_&lt;Application.productName&gt;
    /// </summary>
    [DefaultExecutionOrder(-1000)] // 尽早初始化
    public class UnityUseRuntimeServer : MonoBehaviour
    {
        /// <summary>是否在 Awake 时自动启动（默认 true）</summary>
        [SerializeField] private bool _autoStart = true;

        /// <summary>自定义管道路径（留空则使用默认：unity_use_runtime_&lt;productName&gt;）</summary>
        [SerializeField] private string _pipeNameOverride;

        private INamedPipeServer? _pipeServer;
        private UcmdCommandHandler? _commandHandler;
        private string? _pipeName;

        private void Awake()
        {
            if (!_autoStart) return;

            _pipeName = string.IsNullOrEmpty(_pipeNameOverride)
                ? $"unity_use_runtime_{SanitizePipeName(Application.productName)}"
                : _pipeNameOverride;

            _commandHandler = new UcmdCommandHandler();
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
        }

        /// <summary>
        /// 注册 Runtime 可用的命令。子类可重写以添加自定义命令。
        /// </summary>
        protected virtual void RegisterCommands(UcmdCommandHandler handler)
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
