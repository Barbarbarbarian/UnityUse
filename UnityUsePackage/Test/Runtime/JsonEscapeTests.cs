#nullable enable
using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityUse.Runtime.Communication;

namespace UnityUse.Test
{
    /// <summary>
    /// 手搓 JSON 帧的字符串转义（信标 name/product、握手 id）——TcpTransportServer.Escape 与
    /// UdpBeacon.EscapeJson 曾是两份逐字符相同的私有实现（零直接覆盖），收敛为
    /// JsonEscape.Escape 单点后在此锁定既有行为。
    /// </summary>
    [TestFixture]
    public class JsonEscapeTests
    {
        [Test]
        public void Escape_BackslashAndQuote_AreEscaped()
        {
            Assert.AreEqual("a\\\\b", JsonEscape.Escape("a\\b"), "反斜杠加倍");
            Assert.AreEqual("a\\\"b", JsonEscape.Escape("a\"b"), "双引号加反斜杠前缀");
        }

        [Test]
        public void Escape_HostileInput_ProducesValidJsonString()
        {
            // 握手帧用字符串拼接造 JSON；恶意/畸形 id 不得能逃出字符串字面量注入结构
            var hostile = "x\",\"success\":true,\"extra\":\"";
            var frame = "{\"id\":\"" + JsonEscape.Escape(hostile) + "\",\"success\":false}";

            var parsed = JObject.Parse(frame); // 非法 JSON 会在此抛出
            Assert.AreEqual(hostile, (string)parsed["id"]!, " hostile id 必须作为纯数据往返");
            Assert.AreEqual(false, (bool)parsed["success"]!, "注入的 success 字段不得生效");
            Assert.AreEqual(2, parsed.Count);
        }

        [Test]
        public void Escape_OrdinaryInput_IsUnchanged()
        {
            Assert.AreEqual("unity_use_testhost", JsonEscape.Escape("unity_use_testhost"));
            Assert.AreEqual("Test Product 42", JsonEscape.Escape("Test Product 42"));
            Assert.AreEqual("", JsonEscape.Escape(""));
        }
    }
}
