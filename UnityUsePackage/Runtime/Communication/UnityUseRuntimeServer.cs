#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using UnityUse.Runtime.Commands;
using UnityUse.Runtime.Communication.Protocol;
using UnityUse.Runtime.Communication;
using UnityUse.Runtime.Tasks;
using UnityEngine;

namespace UnityUse.Runtime
{
    /// <summary>
    /// 运行时服务端 MonoBehaviour（单例）。
    /// 同时支持 NamedPipe（本地）和 TCP（局域网远程）两种传输方式。
    /// 挂载到场景中任意 GameObject 上，在 Awake 时启动监听。
    /// 跨场景持久化（DontDestroyOnLoad），重复挂载自动销毁。
    ///
    /// Editor 模式下默认不启动（Editor 已有 UnityUseService 处理命令），
    /// 可通过 _startInEditor = true 强制开启（仅调试用）。
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class UnityUseRuntimeServer : MonoBehaviour
    {
        /// <summary>单例引用</summary>
        public static UnityUseRuntimeServer? Instance { get; private set; }

        /// <summary>是否在 Awake 时自动启动（默认 true）</summary>
        [SerializeField] private bool _autoStart = true;

        /// <summary>是否在 Editor 模式下也启动（默认 false）</summary>
        [SerializeField] private bool _startInEditor = false;

        /// <summary>自定义管道路径（留空则使用默认）</summary>
        [SerializeField] private string _pipeNameOverride = null!;

        /// <summary>TCP 端口（0=禁用 TCP，>0=监听该端口供局域网远程连接）。
        /// 默认 0（2026-10-27，BREAKING for 新放置的组件）：网络监听一律显式开启——
        /// 默认开既是无鉴权暴露面，也会让打包的 Player 一启动就触发 Windows 防火墙
        /// 弹窗。存量已放置组件的序列化值（62211）不受字段默认值变化影响。</summary>
        [SerializeField] private int _tcpPort = 0;

        /// <summary>
        /// 配对令牌哈希（sha256(token) 的十六进制小写；空 = 不鉴权）。
        /// 明文 token 永不落序列化数据——用 Inspector 的 token 输入框设置（自动哈希）。
        /// 规则（2026-10-27）：Release 构建（!UNITY_EDITOR &amp;&amp; !DEVELOPMENT_BUILD）下
        /// 为空则拒绝启动 TCP（本地管道不受影响）；Development 构建可为空（本机调试
        /// 便利，TCP 监听时打未鉴权警告）。握手协议见 PairingAuth / TcpTransportServer。
        /// </summary>
        [SerializeField] private string _pairingTokenHash = "";

        /// <summary>
        /// 是否响应局域网发现探测（UDP 19876，v2 probe-response；默认 false）。
        /// 发现与直连是两回事：关掉只影响 scan 的自动发现，host:port 直连不受影响。
        /// 两端显式开启（2026-10-21）：客户端需 scan/pair --include-lan 才发探测。
        /// 注意：默认 false——升级前已放置本组件的场景，升级后需在 Inspector 重新
        /// 勾选才恢复发现响应（v2 协议同日起本就跨版本不兼容）。
        /// </summary>
        [SerializeField] private bool _enableLanDiscovery = false;

        // 本地 NamedPipe 服务端
        private NamedPipeServer? _pipeServer;
        // 远程 TCP 服务端
        private TcpTransportServer? _tcpServer;
        // UDP 信标广播器
        private UdpBeacon? _beacon;
        private UnityUseCmdHandler? _commandHandler;
        private string? _pipeName;
        // UDP 信标广播名（可读形态，unity_use_runtime_<product>）：展示/过滤元数据，
        // 与 _pipeName（哈希后缀）刻意分离——客户端经 host:port 连接，不按此名连管道
        private string? _beaconName;

        /// <summary>Player 的"根路径"（Application.dataPath 的父目录，即构建产物目录）——本地管道哈希后缀的输入。</summary>
        private static string BuildRootPath() =>
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;

        private void Awake()
        {
            if (Instance != null)
            {
                Destroy(gameObject);
                return;
            }

#if UNITY_EDITOR
            if (!_startInEditor)
            {
                Destroy(gameObject);
                return;
            }
#endif

            if (!_autoStart) return;

            Instance = this;
            // DontDestroyOnLoad 仅对根物体生效：若被挂在子物体上（如 Prefab 内的调试物体），先脱离父级
            if (transform.parent != null)
                transform.SetParent(null, true);
            DontDestroyOnLoad(gameObject);

            if (!Application.runInBackground)
                Application.runInBackground = true;

            // 本地管道加构建路径哈希（2026-10-27）：同名产品的多个构建共存时不互抢
            // 单实例管道；显式 override 原样使用不加哈希。信标 name 保持可读形态——
            // 纯展示/过滤元数据，客户端从不当管道连它（端点是 TCP host:port）
            var readableName = $"unity_use_runtime_{SanitizePipeName(Application.productName)}";
            _beaconName = readableName;
            _pipeName = string.IsNullOrEmpty(_pipeNameOverride)
                ? $"{readableName}_{PipeNameHash.Suffix(BuildRootPath())}"
                : _pipeNameOverride;

            _commandHandler = new UnityUseCmdHandler();
            RegisterCommands(_commandHandler);

#if ENABLE_IL2CPP
            // IL2CPP 无法编组命名管道异步 overlapped IO 的完成回调
            // （System.Threading.ThreadPoolBoundHandle.OnNativeIOCompleted），
            // 因此 IL2CPP Player 跳过 Named Pipe，本地连接同样走 TCP（localhost）。
            Debug.Log("[UnityUseRuntime] Named pipe server skipped on IL2CPP (overlapped IO not marshalable); use TCP instead");
#else
            // 启动 NamedPipe（本地）
            _pipeServer = new NamedPipeServer(_pipeName);
            // 响应路由回来源通道(见 OnMessageReceived)
            _pipeServer.OnMessageReceivedWithGeneration += (msg, generation) =>
                OnMessageReceived(msg, fromPipe: true, pipeGeneration: generation);
            _pipeServer.Start();
            Debug.Log($"[UnityUseRuntime] Pipe server started: {_pipeName}");
#endif

            // 启动 TCP（远程直连）；发现响应（UdpBeacon）单独门控——默认关，两端显式开启
            if (_tcpPort > 0)
            {
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
                if (string.IsNullOrEmpty(_pairingTokenHash))
                {
                    // fail-closed（2026-10-27）：Release 构建可能发布给终端用户——无鉴权
                    // 命令面不允许出现在发布二进制里。本地管道不受影响；Development 构建
                    // 留空可跑（打警告）。要测 RC：在 Inspector 设置配对令牌后重新构建。
                    Debug.LogWarning(
                        "[UnityUseRuntime] TCP server NOT started: Release build with no pairing token " +
                        "(a shipped binary must not carry an unauthenticated command surface). " +
                        "Local named pipe still runs. To test release candidates over TCP, set a pairing " +
                        "token on the component and rebuild.");
                }
                else
                {
                    StartTcp();
                }
#else
                if (string.IsNullOrEmpty(_pairingTokenHash))
                {
                    Debug.LogWarning(
                        "[UnityUseRuntime] TCP listener UNAUTHENTICATED (no pairing token; development " +
                        "build). Fine on your own machine — set a token before any build leaves it.");
                }
                StartTcp();
#endif
            }

            void StartTcp()
            {
                _tcpServer = new TcpTransportServer(_tcpPort, _pairingTokenHash);
                _tcpServer.OnMessageReceived += msg => OnMessageReceived(msg, fromPipe: false);
                _tcpServer.Start();

                if (_enableLanDiscovery)
                {
                    _beacon = new UdpBeacon(_beaconName, _tcpPort, Application.productName);
                    _beacon.Start();
                    Debug.Log($"[UnityUseRuntime] TCP server started on port {_tcpPort} (authenticated), LAN discovery responding (UDP {UdpBeacon.BeaconPort})");
                }
                else
                {
                    Debug.Log($"[UnityUseRuntime] TCP server started on port {_tcpPort}" +
                              (string.IsNullOrEmpty(_pairingTokenHash) ? " (UNAUTHENTICATED — development build)" : " (authenticated)") +
                              ", LAN discovery OFF (direct host:port connections still work)");
                }
            }
        }

        private void Update()
        {
            RuntimeThreadDispatcher.ProcessQueue();
            RuntimeScreenshotWatcher.Tick();
        }

        private void OnApplicationQuit() => StopAll();

        private void OnDestroy()
        {
            StopAll();
            if (Instance == this) Instance = null;
        }

        private void StopAll()
        {
            _beacon?.Dispose();
            _beacon = null;
            _tcpServer?.Stop();
            _tcpServer = null;
            _pipeServer?.Stop();
            _pipeServer = null;
            RuntimeThreadDispatcher.ClearQueue();
        }

        protected virtual void RegisterCommands(UnityUseCmdHandler handler)
        {
            RuntimeCommands.Initialize();
            RuntimeCommands.RegisterAll(handler, this);
        }

        private void OnMessageReceived(string message, bool fromPipe, long pipeGeneration = 0)
        {
            if (_commandHandler == null) return;

            RuntimeThreadDispatcher.Dispatch(() =>
            {
                try
                {
                    var response = _commandHandler.Handle(message);
                    // 响应只回来源通道:此前广播到所有活跃通道,管道与 TCP 客户端并存时
                    // 另一端会收到未请求的响应帧,其下次收响应时错读到别人的结果
                    if (fromPipe) _pipeServer?.SendMessage(response, pipeGeneration);
                    else _tcpServer?.SendMessage(response);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[UnityUseRuntime] Command error: {ex}");
                }
            });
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
