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
    /// UDP 信标广播器。Player 启动 TCP 后周期性广播信标，
    /// 让局域网内的 CLI/MCP scan 能发现远程实例。
    ///
    /// 信标格式（JSON）:
    /// {"name":"unity_use_runtime_xxx","host":"192.168.1.100","port":12345,"product":"MyApp"}
    ///
    /// 2026-10 批次五加固:
    /// - IP 选择按"带默认网关的 UP 网卡优先"——Dns.GetHostEntry 的地址表顺序不可控,
    ///   装了 Hyper-V/WSL2 的机器常选中虚拟网卡,信标广播 LAN 不可达的地址;
    /// - 每 30 秒重算一次(DHCP 续租/VPN 挂载后不再广播陈旧 IP),变化时重建信标并记日志;
    /// - 无可用 LAN IPv4 时不广播(此前回退 127.0.0.1 还照样全网广播——远端的 scan 会把
    ///   扫描机自己的 Player 当成远程实例配对);
    /// - 发送连续失败 10 次(约 20 秒)告警一次(此前空 catch 永久吞掉,信标静默死亡
    ///   与"Player 没跑"无法区分)。
    /// </summary>
    public class UdpBeacon : IDisposable
    {
        public const int BeaconPort = 19876;
        private const float BroadcastInterval = 2f; // 秒
        private const float IpRefreshInterval = 30f; // 秒
        private const int SendFailureWarnThreshold = 10;

        private readonly string _name;
        private readonly int _tcpPort;
        private readonly string _productName;
        private UdpClient? _udpClient;
        private CancellationTokenSource? _cts;
        private Task? _broadcastTask;
        private byte[]? _beaconData;
        private string? _currentHost;
        private DateTime _lastIpCheckUtc = DateTime.MinValue;
        private int _consecutiveSendFailures;
        private bool _suppressedLogged;

        public UdpBeacon(string name, int tcpPort, string productName)
        {
            _name = name;
            _tcpPort = tcpPort;
            _productName = productName;
        }

        public void Start()
        {
            if (_broadcastTask != null) return;

            try
            {
                var localIp = SelectBroadcastIp();
                if (localIp == null)
                {
                    Debug.LogWarning(
                        "[UnityMcp-Beacon] No usable LAN IPv4 address (only loopback/APIPA?) — " +
                        "beacon NOT broadcasting. Remote discovery disabled until a LAN address appears.");
                    return;
                }

                _udpClient = new UdpClient();
                _udpClient.EnableBroadcast = true;

                _currentHost = localIp;
                _beaconData = BuildBeaconData(localIp);

                _cts = new CancellationTokenSource();
                _lastIpCheckUtc = DateTime.UtcNow;
                _broadcastTask = Task.Run(() => BroadcastLoop(_cts.Token));
                Debug.Log($"[UnityMcp-Beacon] Broadcasting on UDP {BeaconPort}: {Encoding.UTF8.GetString(_beaconData)}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UnityMcp-Beacon] Failed to start: {ex.Message}");
            }
        }

        public void Stop()
        {
            _cts?.Cancel();
            try { _broadcastTask?.Wait(TimeSpan.FromSeconds(1)); } catch { }
            _broadcastTask = null;

            try { _udpClient?.Dispose(); } catch { }
            _udpClient = null;
            _cts?.Dispose();
            _cts = null;
        }

        private async Task BroadcastLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                var sendThisRound = _beaconData;

                if ((DateTime.UtcNow - _lastIpCheckUtc).TotalSeconds >= IpRefreshInterval)
                {
                    _lastIpCheckUtc = DateTime.UtcNow;
                    var ip = SelectBroadcastIp();
                    if (ip == null)
                    {
                        // 网络暂时没了(网卡禁用/DHCP 失租):暂停广播而不是继续发不可达地址
                        if (!_suppressedLogged)
                        {
                            Debug.LogWarning("[UnityMcp-Beacon] LAN address lost — pausing broadcasts until it returns.");
                            _suppressedLogged = true;
                        }
                        sendThisRound = null;
                    }
                    else
                    {
                        if (_suppressedLogged)
                        {
                            Debug.Log($"[UnityMcp-Beacon] LAN address recovered: {ip}");
                            _suppressedLogged = false;
                        }
                        if (ip != _currentHost)
                        {
                            Debug.Log($"[UnityMcp-Beacon] Host IP changed {_currentHost} -> {ip}; rebuilding beacon.");
                            _currentHost = ip;
                            _beaconData = BuildBeaconData(ip);
                        }
                        sendThisRound = _beaconData;
                    }
                }

                if (sendThisRound != null && _udpClient != null)
                {
                    try
                    {
                        var endpoint = new IPEndPoint(IPAddress.Broadcast, BeaconPort);
                        await _udpClient.SendAsync(sendThisRound, sendThisRound.Length, endpoint);
                        _consecutiveSendFailures = 0;
                    }
                    catch
                    {
                        _consecutiveSendFailures++;
                        if (_consecutiveSendFailures == SendFailureWarnThreshold)
                        {
                            Debug.LogWarning(
                                $"[UnityMcp-Beacon] {SendFailureWarnThreshold} consecutive send failures " +
                                "(network unreachable / socket closed?) — beacon may be dead; " +
                                "this is what 'scan finds nothing while the Player runs' looks like.");
                        }
                    }
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(BroadcastInterval), ct);
                }
                catch (OperationCanceledException) { break; }
            }
        }

        private byte[] BuildBeaconData(string host) =>
            Encoding.UTF8.GetBytes(
                $"{{\"name\":\"{EscapeJson(_name)}\",\"host\":\"{host}\",\"port\":{_tcpPort},\"product\":\"{EscapeJson(_productName)}\"}}");

        /// <summary>
        /// 选择用于广播的本机 IPv4:带默认网关的 UP 网卡优先(真实局域网路径;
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
