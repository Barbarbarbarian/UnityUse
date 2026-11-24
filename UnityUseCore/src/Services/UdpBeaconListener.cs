using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityUse.Core.Models;

namespace UnityUse.Core.Services
{
    /// <summary>
    /// UDP 发现客户端（发现协议 v2，2026-10-19）。绑定一个**随机端口**，向
    /// 255.255.255.255:19876 广播 PROBE 探测包（魔数 NOVAUNITY_PROBE_V2），
    /// Player 侧 UdpBeacon 收到后把信标 JSON 单播回复到本端口。
    ///
    /// 为什么不绑 19876 收广播（v1 形态）：绑定固定端口收"未请求的入站包"会触发
    /// Windows 防火墙弹窗（对 UnityUse.exe / UnityMcpServer.exe 各一次，且只在
    /// 局域网恰有信标广播时弹——"初始化 UnityUse 时有时弹防火墙对话框"的根因）。
    /// 随机端口 + 只收"自己探测的单播回复"：回复匹配出站会话状态，防火墙不弹。
    ///
    /// 兼容性（BREAKING，实验特性同版本部署）：只广播不回探测的 v1 Player
    /// 不再被 scan 发现；v2 Player 也不再周期广播（v1 客户端同理发现不了）。
    /// </summary>
    public static class UdpBeaconListener
    {
        /// <summary>
        /// 发现端口（与 Player 侧 UdpBeacon.BeaconPort 一致；本端不绑定它）
        /// </summary>
        public const int BeaconPort = 19876;

        /// <summary>探测包魔数（与 Player 侧 UdpBeacon.ProbeMagic 一致）。</summary>
        private const string ProbeMagic = "NOVAUNITY_PROBE_V2";

        /// <summary>
        /// 发探测、收回复，发现局域网内的远程 UnityUse 实例。
        /// </summary>
        /// <param name="query">项目名过滤（子串匹配，null = 不过滤）</param>
        /// <param name="timeoutMs">等待回复的超时（毫秒），超时后返回已收集的结果</param>
        public static IEnumerable<PipeInfo> Discover(string? query = null, int timeoutMs = 2000)
        {
            var results = new List<PipeInfo>();
            var seen = new HashSet<string>(); // 去重 key = host:port

            try
            {
                // 随机端口（0.0.0.0:0）：只收自己探测的单播回复——见类注释的防火墙说明
                using var udp = new UdpClient(0);
                udp.EnableBroadcast = true;
                udp.Client.ReceiveTimeout = 200; // 每次接收最多等 200ms

                var probe = Encoding.ASCII.GetBytes(ProbeMagic);
                udp.Send(probe, probe.Length, new IPEndPoint(IPAddress.Broadcast, BeaconPort));

                var endpoint = new IPEndPoint(IPAddress.Any, 0);
                var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);

                while (DateTime.UtcNow < deadline)
                {
                    string json;
                    try
                    {
                        var data = udp.Receive(ref endpoint);
                        json = Encoding.UTF8.GetString(data);
                    }
                    catch (SocketException) when (DateTime.UtcNow >= deadline)
                    {
                        break; // 超时
                    }
                    catch (SocketException)
                    {
                        continue; // ReceiveTimeout 触发，继续等后续回复
                    }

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
            }
            catch (SocketException ex)
            {
                // 探测发送失败（无网卡/网络栈异常），跳过 UDP 发现——本地管道结果不受影响
                Console.Error.WriteLine($"[UdpBeaconListener] probe failed: {ex.Message}");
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
                // 简单 JSON 解析：提取 name, host, port, product, version
                var name = ExtractValue(json, "name");
                var host = ExtractValue(json, "host");
                var portStr = ExtractValue(json, "port");
                var product = ExtractValue(json, "product");
                var versionStr = ExtractValue(json, "version");

                if (string.IsNullOrEmpty(host) || !int.TryParse(portStr, out var port))
                    return null;

                return new PipeInfo
                {
                    Name = name ?? "unknown",
                    ProjectName = product ?? name ?? "unknown",
                    Host = host,
                    Port = port,
                    // 线协议版本槽位（NU-69）：旧 Player 的信标无此键，读作 1（v1 语义）
                    Version = int.TryParse(versionStr, out var v) ? v : 1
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
