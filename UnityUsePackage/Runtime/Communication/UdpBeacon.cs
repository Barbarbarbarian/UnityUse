#nullable enable
using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityUse.Runtime.Communication
{
    /// <summary>
    /// UDP 发现端点（发现协议 v2，2026-10-19）。绑定 UDP 19876 等待客户端的
    /// PROBE 探测包（魔数 NOVAUNITY_PROBE_V2），收到后把信标 JSON 单播回复到
    /// 探测包的来源端口。
    ///
    /// 协议反转的动机（v1 是 Player 周期性全网广播、客户端绑 19876 收）：
    /// 客户端绑定 19876 收"未请求的广播包"会触发 Windows 防火墙弹窗（对
    /// UnityUse.exe / UnityMcpServer.exe 各弹一次，且只在局域网恰有广播时弹——
    /// "初始化时有时弹窗"的根因）。v2 客户端只绑随机端口收"自己探测的单播回复"，
    /// 回复匹配出站会话状态，防火墙不弹；Player 侧监听与既有 TCP 监听共享同一
    /// per-exe 防火墙授权，不新增弹窗。
    ///
    /// 信标格式（JSON）:
    /// {"name":"unity_use_runtime_xxx","host":"192.168.1.100","port":12345,"product":"MyApp"}
    ///
    /// 保留自 v1 的加固：host 按"带默认网关的 UP 网卡优先"选择（Hyper-V/WSL2 虚拟
    /// 网卡几乎不配网关），每次回复前重算（DHCP 续租/VPN 挂载后不再回复陈旧 IP）；
    /// 无可用 LAN IPv4 时不启动（回复误导地址比不回复更糟）。
    ///
    /// 已知限制：SO_REUSEADDR 在 Windows UDP 上语义不可靠，同机多个 Player 时
    /// 只有第一个能绑 19876 响应探测（v1 广播无此限制；同机多远程 Player 属
    /// 实验性边缘场景，记录之）。
    /// </summary>
    internal class UdpBeacon : IDisposable
    {
        public const int BeaconPort = 19876;
        /// <summary>探测包魔数（ASCII）。客户端据此识别协议、避免误回复任意 UDP 流量。</summary>
        public const string ProbeMagic = "NOVAUNITY_PROBE_V2";
        private const float IpRefreshInterval = 30f;

        private readonly string _name;
        private readonly int _tcpPort;
        private readonly string _productName;
        private UdpClient? _probeListener;
        private CancellationTokenSource? _cts;
        private Task? _probeTask;
        private string? _currentHost;
        private DateTime _lastIpCheckUtc = DateTime.MinValue;
        private readonly object _beaconLock = new();

        public UdpBeacon(string name, int tcpPort, string productName)
        {
            _name = name;
            _tcpPort = tcpPort;
            _productName = productName;
        }

        public void Start()
        {
            if (_probeTask != null) return;

            try
            {
                var localIp = SelectBroadcastIp();
                if (localIp == null)
                {
                    Debug.LogWarning(
                        "[UnityMcp-Beacon] No usable LAN IPv4 address (only loopback/APIPA?) — " +
                        "beacon NOT responding to probes. Remote discovery disabled until a LAN address appears.");
                    return;
                }

                lock (_beaconLock)
                {
                    _currentHost = localIp;
                    _lastIpCheckUtc = DateTime.UtcNow;
                }

                _probeListener = new UdpClient(BeaconPort);
                _probeListener.Client.ReceiveTimeout = 500;

                _cts = new CancellationTokenSource();
                _probeTask = Task.Run(() => ProbeLoop(_cts.Token));
                Debug.Log($"[UnityMcp-Beacon] Responding to probes on UDP {BeaconPort}: {BuildBeaconData(localIp)}");
            }
            catch (SocketException ex)
            {
                // 同机已有一个 Player 绑了 19876（SO_REUSEADDR 在 Windows UDP 上不可靠）：
                // 本实例不再响应探测，TCP 直连不受影响
                Debug.LogWarning($"[UnityMcp-Beacon] Cannot bind UDP {BeaconPort} ({ex.Message}) — " +
                                 "another local instance owns discovery; this instance is discoverable only via direct host:port.");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UnityMcp-Beacon] Failed to start: {ex.Message}");
            }
        }

        public void Stop()
        {
            _cts?.Cancel();
            try { _probeTask?.Wait(TimeSpan.FromSeconds(1)); } catch { }
            _probeTask = null;

            try { _probeListener?.Dispose(); } catch { }
            _probeListener = null;
            _cts?.Dispose();
            _cts = null;
        }

        private async Task ProbeLoop(CancellationToken ct)
        {
            var listener = _probeListener!;
            while (!ct.IsCancellationRequested)
            {
                UdpReceiveResult received;
                try
                {
                    received = await listener.ReceiveAsync();
                }
                catch (SocketException)
                {
                    // ReceiveTimeout 触发（无探测到达）——继续等
                    continue;
                }
                catch (ObjectDisposedException)
                {
                    break; // Stop() 已释放
                }

                if (!IsProbe(received.Buffer)) continue;

                // 每次回复前检查 IP 是否需要重算（节流：IpRefreshInterval 内不重复扫网卡）
                string? host;
                lock (_beaconLock)
                {
                    if ((DateTime.UtcNow - _lastIpCheckUtc).TotalSeconds >= IpRefreshInterval)
                    {
                        _lastIpCheckUtc = DateTime.UtcNow;
                        var ip = SelectBroadcastIp();
                        if (ip != null && ip != _currentHost)
                        {
                            Debug.Log($"[UnityMcp-Beacon] Host IP changed {_currentHost} -> {ip}; rebuilding beacon.");
                            _currentHost = ip;
                        }
                    }
                    host = _currentHost;
                }

                if (host == null)
                {
                    // 网卡在运行中丢失（DHCP 失租/网卡禁用）：不回复比回复陈旧/错误地址好
                    continue;
                }

                try
                {
                    var data = Encoding.UTF8.GetBytes(BuildBeaconData(host));
                    await listener.SendAsync(data, data.Length, received.RemoteEndPoint);
                }
                catch
                {
                    // 单次回复失败（对端已关/网络抖动）静默——下一次探测会再试
                }
            }
        }

        private static bool IsProbe(byte[] buffer)
        {
            if (buffer.Length != ProbeMagic.Length) return false;
            for (var i = 0; i < buffer.Length; i++)
            {
                if ((byte)ProbeMagic[i] != buffer[i]) return false;
            }
            return true;
        }

        private string BuildBeaconData(string host) =>
            // version 是线协议版本槽位（NU-69）：发现层先于连接层宣告协议代际，
            // 客户端据此在握手前即可判别新旧 Player。旧客户端忽略未知字段。
            $"{{\"name\":\"{EscapeJson(_name)}\",\"host\":\"{host}\",\"port\":{_tcpPort},\"product\":\"{EscapeJson(_productName)}\",\"version\":1}}";

        /// <summary>
        /// 选择用于宣告的本机 IPv4:带默认网关的 UP 网卡优先(真实局域网路径;
        /// Hyper-V/WSL2/VirtualBox 虚拟网卡几乎不配网关)。无可用的返回 null。
        /// </summary>
        private static string? SelectBroadcastIp()
        {
            try
            {
                string? fallback = null;
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    var props = nic.GetIPProperties();
                    var hasGateway = props.GatewayAddresses.Count > 0;
                    foreach (var addr in props.UnicastAddresses)
                    {
                        var ip = addr.Address;
                        if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (IPAddress.IsLoopback(ip)) continue;
                        if (ip.ToString().StartsWith("169.254.", StringComparison.Ordinal)) continue; // APIPA
                        if (hasGateway) return ip.ToString();
                        if (fallback == null) fallback = ip.ToString();
                    }
                }
                return fallback;
            }
            catch
            {
                return null;
            }
        }

        private static string EscapeJson(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

        public void Dispose()
        {
            Stop();
        }
    }
}
