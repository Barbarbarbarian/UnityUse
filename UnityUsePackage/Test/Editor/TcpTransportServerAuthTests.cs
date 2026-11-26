#nullable enable
using System;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NUnit.Framework;
using UnityUse.Runtime.Communication;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 配对鉴权协议测试（2026-10-27）：环回 TCP 上的完整握手——未鉴权 ping 回
    /// AUTH_REQUIRED+nonce、正确 proof 放行、错误 proof 三击断连；外加公式锁定
    /// （与 UnityUseCore.PairingAuth 镜像实现共享同一向量——两侧任一漂移即红）。
    /// 威胁模型与协议设计见 PairingAuth / TcpTransportServer.HandleAuthGate。
    /// </summary>
    [TestFixture]
    public class TcpTransportServerAuthTests
    {
        private static readonly string TestToken = "test-token-123";
        private static readonly string TestNonce = "00112233445566778899aabbccddeeff";
        // sha256("test-token-123") / sha256(hash+nonce) —— python hashlib 独立计算的锁定向量
        private const string ExpectedHash = "19b6b086eebb807f54e6327309dec0ff347a6c3c30bf3bb396f167513eba3475";
        private const string ExpectedProof = "9b89935c64db57ff6439992d10224d8b92300607ba4067092741cc82d3a84e28";

        [Test]
        public void PairingAuth_Formula_LockedToKnownVectors()
        {
            Assert.AreEqual(ExpectedHash, PairingAuth.HashToken(TestToken));
            Assert.AreEqual(ExpectedProof, PairingAuth.ComputeProof(ExpectedHash, TestNonce));
        }

        /// <summary>
        /// Inspector"Set"落盘的哈希必须等于握手校验所用的 pairingHash：Inspector 曾自带一份
        /// SHA-256 十六进制实现（与 PairingAuth 平行），两份实现各自演化会让"Inspector 设了
        /// 令牌、客户端却永远握不上手"。钉到同一锁定向量上。
        /// </summary>
        [Test]
        public void InspectorTokenHash_MatchesHandshakePairingHash()
        {
            Assert.AreEqual(ExpectedHash,
                UnityUse.Editor.Communication.UnityUseRuntimeServerEditor.HashTokenForInspector(TestToken));
        }

        [Test]
        public void Auth_ChallengeResponse_RoundTrip()
        {
            var server = StartServer(PairingAuth.HashToken(TestToken), out var port, out _);
            try
            {
                using var client = new TcpClient("127.0.0.1", port);
                using var stream = client.GetStream();
                stream.ReadTimeout = 3000;

                // 1) 未鉴权 ping → AUTH_REQUIRED + nonce
                var pingResp = SendFrame(stream, "{\"id\":\"p1\",\"command\":\"ping\"}");
                StringAssert.Contains("\"nonce\":\"", pingResp);

                // 2) 正确 proof → auth success
                var nonce = ExtractNonce(pingResp);
                var proof = PairingAuth.ComputeProof(PairingAuth.HashToken(TestToken), nonce);
                var authResp = SendFrame(stream,
                    "{\"id\":\"a1\",\"command\":\"auth\",\"parameters_json\":\"{\\\"proof\\\":\\\"" + proof + "\\\"}\"}");
                StringAssert.Contains("\"success\":true", authResp);

                // 3) 鉴权后 ping 正常进入命令分发（回显 handler 响应）。
                // 命令分发走 RuntimeThreadDispatcher（后台线程→主线程队列）——EditMode
                // 同步测试没有 update 循环，由测试代为泵队列
                var pingResp2 = SendFrameDispatched(stream, "{\"id\":\"p2\",\"command\":\"ping\"}");
                StringAssert.Contains("\"command\":\"echo\"", pingResp2);
            }
            finally
            {
                server.Stop();
            }
        }

        [Test]
        public void Auth_WrongProof_ThreeStrikes_Disconnects()
        {
            var server = StartServer(PairingAuth.HashToken(TestToken), out var port, out _);
            try
            {
                using var client = new TcpClient("127.0.0.1", port);
                using var stream = client.GetStream();
                stream.ReadTimeout = 3000;

                var pingResp = SendFrame(stream, "{\"id\":\"p1\",\"command\":\"ping\"}");
                StringAssert.Contains("AUTH_REQUIRED", pingResp);

                for (var i = 1; i <= 3; i++)
                {
                    var resp = SendFrame(stream,
                        "{\"id\":\"a" + i + "\",\"command\":\"auth\",\"parameters_json\":\"{\\\"proof\\\":\\\"deadbeef\\\"}\"}");
                    StringAssert.Contains("AUTH_FAILED", resp);
                }

                // 第 4 帧无处可去：连接已被服务端关闭。断连可能落在写入（TCP RST 后的
                // Write 抛"软件中止了已建立的连接"）或读取（返回 EOF/IO 异常）任一侧——
                // 把整段写入+读取都纳入预期异常
                Assert.Catch<Exception>(() => // Catch 而非 Throws：断连异常可能是 IOException/SocketException 派生链上任一环
                {
                    var frame = Encoding.UTF8.GetBytes("{\"id\":\"p9\",\"command\":\"ping\"}");
                    var len = BitConverter.GetBytes(frame.Length);
                    stream.Write(len, 0, 4);
                    stream.Write(frame, 0, frame.Length);
                    stream.Flush();
                    var first = stream.ReadByte();
                    if (first < 0) throw new InvalidOperationException("connection closed by server");
                });
            }
            finally
            {
                server.Stop();
            }
        }

        [Test]
        public void NoPairingHash_ProtocolUnchanged()
        {
            // 不配 token 的服务端：协议与历史版本逐字节一致——首帧直接进命令分发
            var server = StartServer(null, out var port, out _);
            try
            {
                using var client = new TcpClient("127.0.0.1", port);
                using var stream = client.GetStream();
                stream.ReadTimeout = 3000;
                var resp = SendFrameDispatched(stream, "{\"id\":\"p1\",\"command\":\"ping\"}");
                StringAssert.Contains("\"command\":\"echo\"", resp);
            }
            finally
            {
                server.Stop();
            }
        }

        private static TcpTransportServer StartServer(string? pairingHash, out int port, out string? lastFrame)
        {
            string? captured = null;
            var rnd = new System.Random();
            TcpTransportServer server;
            // 随机高端口，占用则重试一次（测试环境无并发风险）
            for (var attempt = 0; ; attempt++)
            {
                port = 62900 + rnd.Next(200);
                try
                {
                    server = new TcpTransportServer(port, pairingHash);
                    server.OnMessageReceived += msg =>
                    {
                        captured = msg;
                        // 回显 handler：证明帧已越过鉴权门进入正常分发
                        server.SendMessage("{\"id\":\"x\",\"success\":true,\"result\":{\"command\":\"echo\"}}");
                    };
                    server.Start();
                    break;
                }
                catch (SocketException) when (attempt < 1)
                {
                    // 端口被占：换一个
                }
                Thread.Sleep(200); // 给监听启动一点时间（Start 内部异步拉起监听循环）
            }
            lastFrame = null;
            Thread.Sleep(300); // 等 listener 就绪
            return server;
        }

        private static string SendFrame(NetworkStream stream, string json)
        {
            var frame = Encoding.UTF8.GetBytes(json);
            var len = BitConverter.GetBytes(frame.Length);
            stream.Write(len, 0, 4);
            stream.Write(frame, 0, frame.Length);
            stream.Flush();
            return ReadFrame(stream);
        }

        /// <summary>发送经命令分发（dispatch 队列）的帧并等待回显：轮询泵主线程队列。</summary>
        private static string SendFrameDispatched(NetworkStream stream, string json)
        {
            var frame = Encoding.UTF8.GetBytes(json);
            var len = BitConverter.GetBytes(frame.Length);
            stream.Write(len, 0, 4);
            stream.Write(frame, 0, frame.Length);
            stream.Flush();
            // 3s→20s（NU-42 负载敏感族，与 ReadExactly 同步加宽）：dispatch 泵 + 回显
            // 在全量套件负载下可超 3s；健康路径通常一两个循环即命中
            for (var i = 0; i < 400; i++)
            {
                RuntimeThreadDispatcher.ProcessQueue();
                if (stream.DataAvailable)
                    return ReadFrame(stream);
                Thread.Sleep(50);
            }
            Assert.Fail("dispatched frame got no echo within 20s (queue not pumped?)");
            return "";
        }

        private static string ReadFrame(NetworkStream stream)
        {
            var lenBuf = new byte[4];
            ReadExactly(stream, lenBuf, 4);
            var length = BitConverter.ToInt32(lenBuf, 0);
            var buf = new byte[length];
            ReadExactly(stream, buf, length);
            return Encoding.UTF8.GetString(buf);
        }

        /// <summary>
        /// Unity Mono 的同步 NetworkStream.Read 在数据晚于读调用到达时会错报超时
        /// （读启动时缓冲已有数据则永远正常——2026-10-27 字节级诊断实测）。测试客户端
        /// 因此只在 DataAvailable 后才发起 Read；真实客户端（.NET Core 异步 IO）不受影响。
        /// 轮询预算 5s→20s（NU-42，与 NU-36 USL 同族）：真实编辑器全量套件负载下服务端
        /// 响应可迟到 5s 以上（UHB 活体 4/5/6 三轮漂移实测）；健康路径零影响——
        /// 数据已在缓冲时轮询立即退出，只有真等待才消耗预算。
        /// </summary>
        private static void ReadExactly(NetworkStream stream, byte[] buffer, int count)
        {
            var total = 0;
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (total < count)
            {
                while (!stream.DataAvailable)
                {
                    if (DateTime.UtcNow > deadline)
                        throw new InvalidOperationException("read poll timeout waiting for " + (count - total) + " bytes");
                    Thread.Sleep(20);
                }
                var n = stream.Read(buffer, total, count - total);
                if (n == 0) throw new InvalidOperationException("connection closed");
                total += n;
            }
        }

        private static string ExtractNonce(string authRequiredJson)
        {
            var marker = "\"nonce\":\"";
            var start = authRequiredJson.IndexOf(marker, StringComparison.Ordinal);
            Assert.Greater(start, 0, "AUTH_REQUIRED 响应应携带 nonce: " + authRequiredJson);
            start += marker.Length;
            var end = authRequiredJson.IndexOf('"', start);
            return authRequiredJson.Substring(start, end - start);
        }
    }
}
