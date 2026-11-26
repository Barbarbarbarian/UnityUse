#nullable enable
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityUse.Editor;
using UnityUse.Runtime.Commands;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 响应序列化的崩溃闸（NU-97）。execute_script 的 return_value 是脚本自由决定的任意 .NET 对象；
    /// 此前 Color / Matrix4x4 的自返回计算属性会让反射序列化无界递归到 StackOverflowException，
    /// 而 SOE 不可捕获——编辑器进程直接死亡（run3l 两次编辑器被杀）。
    /// 锁定三层：① Unity 值类型走紧凑 JSON；② 任何对象图都有界——超深落兜底信封、超长按超限处理；
    /// ③ 转换器不外溢到用户工程里其他用 Newtonsoft 的代码。
    /// 经 UnityUseCmdHandler.Handle 全链路（真实 JsonSettings）。注：①③的用例在护栏被拆掉时
    /// 会以进程死亡告终（SOE 的本性），②的限深用例用有限深度的链，护栏失效时只是普通失败。
    /// </summary>
    [TestFixture]
    public class ResponseSerializationBoundsTests
    {
        private const string OrdinaryColor = "new Color(0.2f, 0.4f, 0.6f, 1f)";

        private static string Roundtrip(object payload, string id = "b1")
        {
            var handler = new UnityUseCmdHandler();
            handler.RegisterCommand("payload", _ => payload);
            return handler.Handle("{\"id\":\"" + id + "\",\"command\":\"payload\"}");
        }

        /// <summary>result 字段的原始 JSON（紧凑）。失败信封没有 result，返回空串。</summary>
        private static string ResultJson(string response)
        {
            var token = JObject.Parse(response)["result"];
            return token?.ToString(Formatting.None) ?? "";
        }

        /// <summary>
        /// 每层都是新对象的链：没有任何重复引用，环检测（Error / Ignore 皆是）原理上无从命中，
        /// 只有限深 writer 拦得住。
        /// </summary>
        private sealed class Chain
        {
            public int n;
            public Chain? next;
        }

        private static Chain ChainOf(int depth)
        {
            var root = new Chain();
            var current = root;
            for (var i = 1; i < depth; i++)
            {
                current.next = new Chain { n = i };
                current = current.next;
            }
            return root;
        }

        private sealed class Theme
        {
            public string name = "";
            public Color color;
        }

        #region ① Unity 值类型走紧凑 JSON

        [Test]
        public void Color_WritesRgba_InsteadOfUnboundedRecursion()
        {
            var json = ResultJson(Roundtrip(new { c = new Color(0.2f, 0.4f, 0.6f, 1f) }));

            StringAssert.Contains("\"c\":{\"r\":0.2,\"g\":0.4,\"b\":0.6,\"a\":1.0}", json);
            StringAssert.DoesNotContain("linear", json, "linear / gamma 是无界递归的源头");
            StringAssert.DoesNotContain("gamma", json);
        }

        [Test]
        public void Matrix4x4_WritesErcFields_InsteadOfUnboundedRecursion()
        {
            var trs = Matrix4x4.TRS(new Vector3(1f, 2f, 3f), Quaternion.Euler(30f, 45f, 60f), new Vector3(2f, 3f, 4f));
            var json = ResultJson(Roundtrip(new { m = trs }));

            StringAssert.Contains("\"m\":{\"e00\":", json);
            StringAssert.Contains("\"e33\":", json);
            StringAssert.DoesNotContain("inverse", json, "inverse 是无界递归的源头");
            Assert.Less(json.Length, 600, "紧凑形态，不是反射展开的嵌套对象");
        }

        [Test]
        public void VectorQuaternionRectBounds_AreCompact_NoComputedProperties()
        {
            Assert.AreEqual("{\"x\":1.0,\"y\":2.0,\"z\":3.0}", ResultJson(Roundtrip(new Vector3(1f, 2f, 3f))));
            Assert.AreEqual("{\"x\":1,\"y\":2}", ResultJson(Roundtrip(new Vector2Int(1, 2))));
            Assert.AreEqual("{\"x\":0.0,\"y\":0.0,\"z\":0.0,\"w\":1.0}", ResultJson(Roundtrip(Quaternion.identity)));
            Assert.AreEqual("{\"x\":1.0,\"y\":2.0,\"width\":3.0,\"height\":4.0}", ResultJson(Roundtrip(new Rect(1f, 2f, 3f, 4f))));
            Assert.AreEqual("{\"center\":{\"x\":0.0,\"y\":0.0,\"z\":0.0},\"size\":{\"x\":1.0,\"y\":1.0,\"z\":1.0}}",
                ResultJson(Roundtrip(new Bounds(Vector3.zero, Vector3.one))));
        }

        [Test]
        public void Vector3_WithNaN_SerializesInsteadOfRecursing()
        {
            // 反射路径下 normalized 对含 NaN 的向量永远不与父节点按值相等——"碰巧安全"失效的形态
            var json = ResultJson(Roundtrip(new Vector3(float.NaN, 0f, 0f)));

            Assert.AreEqual("{\"x\":\"NaN\",\"y\":0.0,\"z\":0.0}", json);
        }

        [Test]
        public void ContainersHoldingColor_Serialize()
        {
            var c = new Color(0.2f, 0.4f, 0.6f, 1f);

            StringAssert.Contains("\"color\":{\"r\":0.2,\"g\":0.4,\"b\":0.6,\"a\":1.0}",
                ResultJson(Roundtrip(new { name = "accent", color = c })), "匿名对象");
            StringAssert.Contains("\"c\":{\"r\":0.2", ResultJson(Roundtrip(
                new Dictionary<string, object?> { ["c"] = c })), "Dictionary<string, object>");
            StringAssert.Contains("{\"r\":0.2,\"g\":0.4,\"b\":0.6,\"a\":1.0}", ResultJson(Roundtrip(new List<Color> { c })), "List<Color>");
            StringAssert.Contains("\"color\":{\"r\":0.2", ResultJson(Roundtrip(new Theme { name = "t", color = c })), "POCO 字段");
        }

        [Test]
        public void UnityObjects_StillWriteDescriptors()
        {
            var go = new GameObject("NU97_DESC_TMP");
            try
            {
                var json = ResultJson(Roundtrip(new { go, c = new Color(0.2f, 0.4f, 0.6f, 1f) }));
                StringAssert.Contains("\"go\":{\"_type\":\"GameObject\"", json, "既有的描述符行为不回归");
                StringAssert.Contains("\"c\":{\"r\":0.2", json);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        #endregion

        #region ② 任何对象图都有界

        [Test]
        public void NestingBeyondCap_ReturnsFallbackEnvelope_NotProcessDeath()
        {
            var json = Roundtrip(ChainOf(200), id: "deep-1");

            StringAssert.Contains("\"id\":\"deep-1\"", json, "兜底信封保留请求 id 供客户端关联");
            StringAssert.Contains("\"success\":false", json);
            StringAssert.Contains("response failed to serialize", json);
            StringAssert.Contains("nesting exceeded", json);
            StringAssert.Contains("get_logs", json, "命令可能已执行——指路控制台而不是让 agent 重跑");
        }

        [Test]
        public void NestingWithinCap_SerializesNormally()
        {
            var json = Roundtrip(ChainOf(60), id: "ok-depth");

            StringAssert.Contains("\"success\":true", json);
            StringAssert.Contains("\"result\":{\"n\":0,\"next\":{\"n\":1,", json);
        }

        [Test]
        public void RunawayOutput_StoppedWhileWriting_ReportedAsTooLarge()
        {
            // 5M 字符远超 256KB 的响应上限——写出途中就停，不必先把整串造出来
            var json = Roundtrip(new string('x', 5 * 1024 * 1024), id: "big-1");

            StringAssert.Contains("RESPONSE_TOO_LARGE", json);
        }

        [Test]
        public void OversizedButBoundedOutput_KeepsExactSizeMessage()
        {
            // 256KB ~ 写出上限之间：写完后按既有逻辑判定，报文带精确字节数（既有行为不回归）
            var json = Roundtrip(new string('x', 300 * 1024), id: "big-2");

            // 报文带精确字节数（负载 307200 + 信封开销），不是估算值
            StringAssert.Contains("RESPONSE_TOO_LARGE: response size 307", json);
            StringAssert.Contains("bytes exceeds maximum 262144 bytes", json);
        }

        [Test]
        public void OrdinaryResponse_IsByteIdenticalToUnboundedSerialization()
        {
            var payload = new { name = "普通 名字", count = 3, items = new[] { 1, 2, 3 }, flag = true };
            var json = Roundtrip(payload, id: "same-1");

            Assert.AreEqual(JsonConvert.SerializeObject(payload), ResultJson(json),
                "不涉及 Unity 值类型的负载，输出与 JsonConvert.SerializeObject 逐字节一致");
        }

        #endregion

        #region ③ 转换器不外溢

        [Test]
        public void OtherNewtonsoftUsers_KeepDefaultBehavior()
        {
            // 用户工程里其他用 Newtonsoft 的代码走默认设置。在 UnityUse 序列化过同样的类型之后，
            // 它们的行为必须不变——默认设置下 UnityEngine.Object / Color 的反射展开会触发
            // 可捕获的环检测异常，而不是被 UnityUse 的转换器接管
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var go = new GameObject("NU97_ISO_TMP");
            try
            {
                Assert.Throws<JsonSerializationException>(() => JsonConvert.SerializeObject(font), "基线：默认设置下 Font 的反射展开报环");
                Assert.Throws<JsonSerializationException>(() => JsonConvert.SerializeObject(new Color(0.2f, 0.4f, 0.6f, 1f)), "基线：默认设置下 Color 的反射展开报环");

                StringAssert.Contains("\"_type\":\"Font\"", ResultJson(Roundtrip(new { font, go })));
                StringAssert.Contains("\"r\":0.2", ResultJson(Roundtrip(new Color(0.2f, 0.4f, 0.6f, 1f))));

                Assert.Throws<JsonSerializationException>(() => JsonConvert.SerializeObject(font), "UnityObjectConverter 不得外溢");
                Assert.Throws<JsonSerializationException>(() => JsonConvert.SerializeObject(new Color(0.2f, 0.4f, 0.6f, 1f)), "值类型转换器不得外溢");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        #endregion

        #region 端到端：真实脚本经真实命令

        private static readonly Regex AuditLine = new Regex(@"\[UCMD\] execute_code \(\d+ chars\):");

        /// <summary>LogAssert 需要 log scope——无头反射 runner 没有时跳过注册（两边兼容）。</summary>
        private static void ExpectLog(LogType type, Regex pattern)
        {
            try
            {
                LogAssert.Expect(type, pattern);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("No log scope"))
            {
            }
        }

        private static JObject ExecuteCode(string code)
        {
            var handler = new UnityUseCmdHandler();
            handler.RegisterCommand("execute_code", ScriptCommands.ExecuteCode);
            var request = JsonConvert.SerializeObject(new
            {
                id = "e2e",
                command = "execute_code",
                parameters_json = JsonConvert.SerializeObject(new { code })
            });
            return JObject.Parse(handler.Handle(request));
        }

        [Test]
        public void Script_ReturningColor_ReachesClientAsRgba()
        {
            // 成功路径：修复前这会让编辑器进程死亡
            ExpectLog(LogType.Log, AuditLine);
            var result = ExecuteCode("return " + OrdinaryColor + ";")["result"]!;

            Assert.IsTrue((bool)result["success"]!, result.ToString());
            Assert.AreEqual("{\"r\":0.2,\"g\":0.4,\"b\":0.6,\"a\":1.0}", result["data"]!["return_value"]!.ToString(Formatting.None));
        }

        [Test]
        public void ScriptFailingAfterColorAssignment_ResponseStillDelivered()
        {
            // NU-97 原形：最后一条完成的语句是颜色赋值，随后数组越界——失败响应原样送达，进程存活
            ExpectLog(LogType.Log, AuditLine);
            ExpectLog(LogType.Error, new Regex(@"\[UCMD\] Script failed"));
            var result = ExecuteCode(
                "var c = Color.black; c = " + OrdinaryColor + "; var a = new int[] { 1 }; var x = a[56];")["result"]!;

            Assert.IsFalse((bool)result["success"]!, result.ToString());
            StringAssert.Contains("Index", (string)result["errors"]![0]!["message"]!);
            Assert.AreEqual(0.2, (double)result["data"]!["return_value"]!["r"]!, "失败响应里的 return_value 同样是紧凑形态");
        }

        #endregion
    }
}
