#if UNITY_EDITOR
#nullable enable
using NUnit.Framework;
using UnityUse.Runtime.Communication;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// NU-144 B 半条：迟到响应丢弃的分级披露。只读命令 = 例行簿记（Log）；
    /// 副作用/未知命令 = Warning + "已执行、重试会重跑" 指引 + id 标记。
    /// 纯函数锁定分类表与措辞；接线（NamedPipeServer 发送路径）由活体复现覆盖。
    /// </summary>
    [TestFixture]
    public class StaleResponseDropTests
    {
        private const string Envelope =
            "{\"id\":\"b847bd27-ca8b-4b71-83c3-bd676bdb6cdd\",\"success\":true,\"result\":{}}";

        [Test]
        public void ReadOnlyCommands_ClassifiedQuiet()
        {
            foreach (var cmd in new[] { "ping", "status", "usl_status", "get_logs", "get_object",
                                        "list_hierarchy", "list_addons", "find_objects",
                                        "find_references", "debug_get_state", "profile_analyze" })
            {
                Assert.IsTrue(StaleResponseDrop.IsReadOnly(cmd), cmd + " 应为只读");
                var (warning, text) = StaleResponseDrop.Compose(cmd, 1, 2, Envelope);
                Assert.IsFalse(warning, cmd + " 应保持 Log 级");
                StringAssert.Contains("Dropping stale response for pipe generation 1 (current 2)", text, cmd);
                StringAssert.Contains("[command: " + cmd + "]", text, cmd);
                // 命令名与 id/success 标记照带——降级不降可诊断性
                StringAssert.Contains("[id: b847bd27-ca8b-4b71-83c3-bd676bdb6cdd, success: True]", text, cmd);
            }
        }

        [Test]
        public void SideEffectCommands_WarnWithRetryGuidance()
        {
            foreach (var cmd in new[] { "execute_script", "execute_code", "click_ui",
                                        "fill_inputfield", "play_mode", "refresh_assets",
                                        "run_tests", "run_usl", "scan_test",
                                        "capture_screenshot", "debug_set_breakpoints" })
            {
                Assert.IsFalse(StaleResponseDrop.IsReadOnly(cmd), cmd + " 应为副作用");
                var (warning, text) = StaleResponseDrop.Compose(cmd, 23, 24, Envelope);
                Assert.IsTrue(warning, cmd + " 应升 Warning");
                StringAssert.Contains("pipe generation 23 -> 24", text, cmd);
                StringAssert.Contains("[command: " + cmd + "]", text, cmd);
                StringAssert.Contains("ALREADY RAN", text, cmd);
                StringAssert.Contains("retry re-runs it", text, cmd);
                StringAssert.Contains("check get_logs (filter by this id) before retrying", text, cmd);
                StringAssert.Contains("[id: b847bd27-ca8b-4b71-83c3-bd676bdb6cdd, success: True]", text, cmd);
            }
        }

        [Test]
        public void UnknownOrNullLabel_FailsClosedToWarning()
        {
            foreach (var cmd in new string?[] { null, "", "typo_command", "Ping", "EXECUTE_SCRIPT" })
            {
                Assert.IsFalse(StaleResponseDrop.IsReadOnly(cmd), (cmd ?? "null") + " 未知标签按副作用处置");
                var (warning, text) = StaleResponseDrop.Compose(cmd, 5, 6, Envelope);
                Assert.IsTrue(warning, (cmd ?? "null") + " 未知标签应 Warning");
                // 大小写敏感：wire 命令名恒小写，异常大小写不属于已知只读集
                StringAssert.Contains("[command: " + (cmd == null ? "unknown" : cmd) + "]", text);
            }
        }

        [Test]
        public void MalformedEnvelope_TagsSkipped_MessageIntact()
        {
            var (warning, text) = StaleResponseDrop.Compose("ping", 1, 2, "not-json{");
            Assert.IsFalse(warning);
            StringAssert.Contains("Dropping stale response for pipe generation 1 (current 2)", text);
            StringAssert.DoesNotContain("[id:", text, "解析失败的信封不带标记");

            var (warning2, text2) = StaleResponseDrop.Compose("execute_script", 1, 2, "");
            Assert.IsTrue(warning2);
            StringAssert.Contains("ALREADY RAN", text2);
        }
    }
}
#endif
