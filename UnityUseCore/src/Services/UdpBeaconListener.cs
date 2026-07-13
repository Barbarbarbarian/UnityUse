using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityUse.Core.Models;

namespace UnityUse.Core.Services
{
    /// <summary>
    /// UDP 信标监听器。CLI/MCP scan 时监听局域网内的 UnityUse 信标，
    /// 发现远程 TCP 可连接的 Player 实例。
    /// </summary>
    public static class UdpBeaconListener
    {
        /// <summary>
        /// 信标广播端口（与 Player 侧 UdpBeacon.BeaconPort 一致）
        /// </summary>
        public const int BeaconPort = 19876;

        /// <summary>
        /// 监听信标，发现局域网内的远程 UnityUse 实例。
        /// </summary>
        /// <param name="query">项目名过滤（子串匹配，null = 不过滤）</param>
        /// <param name="timeoutMs">监听超时（毫秒），超时后返回已收集的结果</param>
        public static IEnumerable<PipeInfo> Discover(string? query = null, int timeoutMs = 2000)
        {
            var results = new List<PipeInfo>();
            var seen = new HashSet<string>(); // 去重 key = host:port

            try
            {
                using var udp = new UdpClient(BeaconPort);
                udp.Client.ReceiveTimeout = 200; // 每次接收最多等 200ms

                var endpoint = new IPEndPoint(IPAddress.Any, 0);
                var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);

                while (DateTime.UtcNow < deadline)
                {
                    try
                    {
                        var data = udp.Receive(ref endpoint);
                        var json = Encoding.UTF8.GetString(data);

                        var info = ParseBeacon(json);
                        if (info == null) continue;

                        var key = $"{info.Host}:{info.Port}";
                        if (seen.Add(key))
                        {
                            // 过滤
                            if (string.IsNullOrEmpty(query) ||
                                info.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                info.ProjectName.Contains(query, StringComparison.OrdinalIgnoreCase))
                            {
                                results.Add(info);
                            }
                        }
                    }
                    catch (SocketException) when (DateTime.UtcNow >= deadline)
                    {
                        break; // 超时
                    }
                    catch (SocketException)
                    {
                        // ReceiveTimeout 触发，继续循环
                    }
                }
            }
            catch (SocketException ex)
            {
                // 端口被占用（多个 scan 同时跑？），跳过 UDP 发现
                Console.Error.WriteLine($"[UdpBeaconListener] Port {BeaconPort} unavailable: {ex.Message}");
            }

            return results;
        }

        /// <summary>
        /// 解析信标 JSON（手工解析，避免引入 JSON 库依赖到这个静态方法）
        /// </summary>
        private static PipeInfo? ParseBeacon(string json)
        {
            try
            {
                // 简单 JSON 解析：提取 name, host, port, product
                var name = ExtractValue(json, "name");
                var host = ExtractValue(json, "host");
                var portStr = ExtractValue(json, "port");
                var product = ExtractValue(json, "product");

                if (string.IsNullOrEmpty(host) || !int.TryParse(portStr, out var port))
                    return null;

                return new PipeInfo
                {
                    Name = name ?? "unknown",
                    ProjectName = product ?? name ?? "unknown",
                    Host = host,
                    Port = port
                };
            }
            catch
            {
                return null;
            }
        }

        private static string? ExtractValue(string json, string key)
        {
            var pattern = $"\"{key}\":\"";
            var start = json.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                // 尝试数字格式（无引号）
                var numPattern = $"\"{key}\":";
                var numStart = json.IndexOf(numPattern, StringComparison.OrdinalIgnoreCase);
                if (numStart < 0) return null;
                numStart += numPattern.Length;
                var numEnd = numStart;
                while (numEnd < json.Length && (char.IsDigit(json[numEnd]) || json[numEnd] == '-'))
                    numEnd++;
                return json.Substring(numStart, numEnd - numStart);
            }
            start += pattern.Length;
            var end = json.IndexOf('"', start);
            if (end < 0) return null;
            return json.Substring(start, end - start);
        }
    }
}
