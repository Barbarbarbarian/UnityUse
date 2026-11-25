#nullable enable
using System.Net;
using System.Net.Sockets;
using System.Text;
using NUnit.Framework;
using UnityUse.Runtime.Communication;

namespace UnityUse.Test
{
    /// <summary>
    /// 发现协议 v2（2026-10-19）往返测试：UdpBeacon 绑 19876 收 PROBE 探测包，
    /// 单播回复信标 JSON 到来源端口。客户端侧的对应行为（随机端口发探测）在
    /// UnityUseCore.UdpBeaconListener（.NET 侧，包测试程序集不可达，靠协议常量
    /// 与本测试共同锚定魔数）。
    /// </summary>
    [TestFixture]
    public class UdpBeaconProbeTests
    {
        [Test]
        public void UdpBeacon_RespondsToProbe_WithBeaconJson()
        {
            var beacon = new UdpBeacon("unity_use_testhost", 62299, "TestProduct");
            beacon.Start();
            try
            {
                using var client = new UdpClient(0);
                client.Client.ReceiveTimeout = 3000;

                var probe = Encoding.ASCII.GetBytes(UdpBeacon.ProbeMagic);
                var endpoint = new IPEndPoint(IPAddress.Any, 0);

                // NU-64：batchmode 冷启动首跑 loopback UDP 往返偶发丢包/延迟（2026-11-22 发布评估
                // 两连跑实证：首跑 3s 超时、60s 后复跑全绿；bind 成功、无端口占用——非代码回归，
                // 判定环境型 flake）。本用例探测重试最多 3 次、间隔 500ms；IgnoresNonProbePackets
                // 的 500ms"无应答"语义一个字不动。
                byte[]? reply = null;
                SocketException? lastTimeout = null;
                for (var attempt = 1; attempt <= 3 && reply == null; attempt++)
                {
                    try
                    {
                        client.Send(probe, probe.Length, new IPEndPoint(IPAddress.Loopback, UdpBeacon.BeaconPort));
                        reply = client.Receive(ref endpoint);
                    }
                    catch (SocketException ex)
                    {
                        lastTimeout = ex;
                        if (attempt < 3) System.Threading.Thread.Sleep(500);
                    }
                }
                Assert.IsNotNull(reply,
                    $"beacon reply not received after 3 probe attempts (last: {lastTimeout?.Message})");

                var json = Encoding.UTF8.GetString(reply!);

                StringAssert.Contains("\"name\":\"unity_use_testhost\"", json);
                StringAssert.Contains("\"port\":62299", json);
                StringAssert.Contains("\"product\":\"TestProduct\"", json);
                StringAssert.Contains("\"host\":\"", json);
            }
            finally
            {
                beacon.Dispose();
            }
        }

        [Test]
        public void UdpBeacon_IgnoresNonProbePackets()
        {
            var beacon = new UdpBeacon("unity_use_testhost2", 62300, "TestProduct");
            beacon.Start();
            try
            {
                using var client = new UdpClient(0);
                client.Client.ReceiveTimeout = 500;

                var garbage = Encoding.ASCII.GetBytes("NOT_A_PROBE_AT_ALL");
                client.Send(garbage, garbage.Length, new IPEndPoint(IPAddress.Loopback, UdpBeacon.BeaconPort));

                var endpoint = new IPEndPoint(IPAddress.Any, 0);
                // 垃圾包不回——Receive 在 500ms 超时上抛 SocketException
                Assert.Throws<SocketException>(() => client.Receive(ref endpoint));
            }
            finally
            {
                beacon.Dispose();
            }
        }
    }
}
