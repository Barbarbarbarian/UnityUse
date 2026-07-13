#nullable enable
using System;
using System.Net;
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
    /// </summary>
    public class UdpBeacon : IDisposable
    {
        public const int BeaconPort = 19876;
        private const float BroadcastInterval = 2f; // 秒

        private readonly string _name;
        private readonly int _tcpPort;
        private readonly string _productName;
        private UdpClient? _udpClient;
        private CancellationTokenSource? _cts;
        private Task? _broadcastTask;
        private byte[]? _beaconData;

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
                _udpClient = new UdpClient();
                _udpClient.EnableBroadcast = true;

                // 获取本机 IP（选第一个非回环 IPv4）
                var localIp = GetLocalIpAddress();
                var json = $"{{\"name\":\"{_name}\",\"host\":\"{localIp}\",\"port\":{_tcpPort},\"product\":\"{EscapeJson(_productName)}\"}}";
                _beaconData = Encoding.UTF8.GetBytes(json);

                _cts = new CancellationTokenSource();
                _broadcastTask = Task.Run(() => BroadcastLoop(_cts.Token));
                Debug.Log($"[UnityMCP-Beacon] Broadcasting on UDP {BeaconPort}: {json}");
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
                try
                {
                    if (_udpClient != null && _beaconData != null)
                    {
                        var endpoint = new IPEndPoint(IPAddress.Broadcast, BeaconPort);
                        await _udpClient.SendAsync(_beaconData, _beaconData.Length, endpoint);
                    }
                }
                catch { }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(BroadcastInterval), ct);
                }
                catch (OperationCanceledException) { break; }
            }
        }

        /// <summary>
        /// 获取本机局域网 IP 地址（第一个非回环、非虚拟的 IPv4 地址）
        /// </summary>
        private static string GetLocalIpAddress()
        {
            try
            {
                var host = Dns.GetHostEntry(Dns.GetHostName());
                foreach (var ip in host.AddressList)
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(ip) &&
                        !ip.ToString().StartsWith("169.254.")) // 跳过 APIPA
                    {
                        return ip.ToString();
                    }
                }
            }
            catch { }
            return "127.0.0.1";
        }

        private static string EscapeJson(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

        public void Dispose()
        {
            Stop();
        }
    }
}
