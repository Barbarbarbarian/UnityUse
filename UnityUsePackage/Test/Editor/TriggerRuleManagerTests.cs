#nullable enable
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityUse.Editor.Utils;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// TriggerRuleManager 测试：触发判定（纯函数 IsDue 直喂值）、登记校验、
    /// 文件镜像恢复（手动播种模拟域重载，照 PendingActionQueueTests 模式）、
    /// 动作执行与 on_error 语义。不驱动 EditorApplication.update、不真实切换 play/pause。
    /// </summary>
    [TestFixture]
    public class TriggerRuleManagerTests
    {
        [SetUp]
        [TearDown]
        public void Reset()
        {
            TriggerRuleManager.ClearForTest();
        }

        // ── IsDue 纯函数 ──

        [Test]
        public void IsDue_DelaySeconds_AtBoundary()
        {
            var rule = MakeRule("delay_seconds", 2.5);
            rule.anchor_time = 1.0;
            Assert.IsFalse(TriggerRuleManager.IsDue(rule, 0, 3.49, 0), "差 0.01s 不应到期");
            Assert.IsTrue(TriggerRuleManager.IsDue(rule, 0, 3.5, 0), "恰好到达应到期");
            Assert.IsTrue(TriggerRuleManager.IsDue(rule, 0, 10.0, 0), "已过应到期");
        }

        [Test]
        public void IsDue_DelayRealtime_AtBoundary()
        {
            var rule = MakeRule("delay_realtime", 5.0);
            rule.anchor_realtime = 100.0;
            Assert.IsFalse(TriggerRuleManager.IsDue(rule, 0, 0, 104.9));
            Assert.IsTrue(TriggerRuleManager.IsDue(rule, 0, 0, 105.0));
        }

        [Test]
        public void IsDue_DelayFrames_AtBoundary()
        {
            var rule = MakeRule("delay_frames", 60);
            rule.anchor_frame = 100;
            Assert.IsFalse(TriggerRuleManager.IsDue(rule, 159, 0, 0), "第 59 帧不应到期");
            Assert.IsTrue(TriggerRuleManager.IsDue(rule, 160, 0, 0), "第 60 帧应到期");
        }

        [Test]
        public void IsDue_FrameIndex_AbsoluteFrameNumber()
        {
            var rule = MakeRule("frame_index", 10000);
            Assert.IsFalse(TriggerRuleManager.IsDue(rule, 9999, 0, 0));
            Assert.IsTrue(TriggerRuleManager.IsDue(rule, 10000, 0, 0));
        }

        [Test]
        public void IsDue_UnknownTriggerType_ReturnsFalse()
        {
            var rule = MakeRule("nonsense", 1);
            Assert.IsFalse(TriggerRuleManager.IsDue(rule, int.MaxValue, double.MaxValue, double.MaxValue));
        }

        // ── 登记校验 ──

        [Test]
        public void Schedule_ConditionParseError_ThrowsImmediately()
        {
            var ex = Assert.Throws<TriggerRuleException>(() =>
                TriggerRuleManager.Schedule(MakeRule("condition", 0, expr: "1 +")));
            StringAssert.Contains("parse", ex!.Message);
            Assert.AreEqual(0, TriggerRuleManager.ActiveCount, "校验失败的规则不应入表");
        }

        [Test]
        public void Schedule_EmptyConditionExpr_Throws()
        {
            Assert.Throws<TriggerRuleException>(() =>
                TriggerRuleManager.Schedule(MakeRule("condition", 0, expr: "  ")));
        }

        [Test]
        public void Schedule_UnknownTriggerType_Throws()
        {
            var ex = Assert.Throws<TriggerRuleException>(() =>
                TriggerRuleManager.Schedule(MakeRule("telepathy", 1)));
            StringAssert.Contains("delay_seconds", ex!.Message, "错误信息应列出合法类型");
        }

        [Test]
        public void Schedule_UnknownActionType_Throws()
        {
            var rule = MakeRule("delay_realtime", 10);
            rule.actions.Add(new ActionSpec { type = "explode_editor" });
            var ex = Assert.Throws<TriggerRuleException>(() => TriggerRuleManager.Schedule(rule));
            StringAssert.Contains("explode_editor", ex!.Message);
        }

        [Test]
        public void Schedule_RunScriptWithoutCode_Throws()
        {
            var rule = MakeRule("delay_realtime", 10);
            rule.actions.Add(new ActionSpec { type = "run_script" });
            Assert.Throws<TriggerRuleException>(() => TriggerRuleManager.Schedule(rule));
        }

        [Test]
        public void Schedule_FrameIndexInPast_Throws()
        {
            // frame_index 0 必已过（编辑器 frameCount 恒 > 0）
            var ex = Assert.Throws<TriggerRuleException>(() =>
                TriggerRuleManager.Schedule(MakeRule("frame_index", 0)));
            StringAssert.Contains("already passed", ex!.Message);
        }

        [Test]
        public void Schedule_PlayStartAnchorMissing_Throws()
        {
            // ClearForTest 已擦除锚；编辑器处于 edit mode 也不会有锚
            var rule = MakeRule("delay_frames", 10);
            rule.anchor_kind = "play_start";
            var ex = Assert.Throws<TriggerRuleException>(() => TriggerRuleManager.Schedule(rule));
            StringAssert.Contains("play_start", ex!.Message);
        }

        [Test]
        public void Schedule_PlayStartAnchorAlreadyPast_Throws()
        {
            // 锚 0 + 延时 0：nowFrame - 0 >= 0 恒成立 → 必"已过"。
            // 不能依赖 Time.frameCount 的大小：edit mode 空闲编辑器几乎不走帧，域重载后还会归零
            TriggerRuleManager.SeedPlayAnchorForTest(0, 0, 0);
            var rule = MakeRule("delay_frames", 0);
            rule.anchor_kind = "play_start";
            Assert.Throws<TriggerRuleException>(() => TriggerRuleManager.Schedule(rule));
        }

        [Test]
        public void Schedule_ValidRule_PersistsToFile()
        {
            var rule = MakeRule("delay_realtime", 9999);
            rule.name = "persist_me";
            var id = TriggerRuleManager.Schedule(rule);

            Assert.AreEqual(1, TriggerRuleManager.ActiveCount);
            Assert.AreEqual(id, rule.id, "返回 id 应与规则一致");
            StringAssert.Contains("persist_me", File.ReadAllText(TriggerRuleManager.PersistKey));
            StringAssert.Contains("persist_me", TriggerRuleManager.ListRulesJson());
        }

        [Test]
        public void Schedule_DuplicateName_ReplacesPendingRule()
        {
            TriggerRuleManager.Schedule(MakeRule("delay_realtime", 9999)); // 默认名
            var first = TriggerRuleManager.Schedule(MakeRule("delay_realtime", 9999));
            var second = TriggerRuleManager.Schedule(MakeRule("delay_realtime", 8888));

            // 三次默认名相同（MakeRule 同名）→ 替换语义：只留最后一条
            Assert.AreEqual(1, TriggerRuleManager.ActiveCount, "同名登记应替换而非叠加");
            Assert.AreEqual(second, TriggerRuleManager.RulesForTest()[0].id);
            Assert.AreNotEqual(first, second);
        }

        [Test]
        public void Schedule_TooManyRules_Throws()
        {
            for (var i = 0; i < 64; i++)
            {
                var rule = MakeRule("delay_realtime", 9999);
                rule.name = "bulk_" + i;
                TriggerRuleManager.Schedule(rule);
            }
            var overflow = MakeRule("delay_realtime", 9999);
            overflow.name = "overflow";
            Assert.Throws<TriggerRuleException>(() => TriggerRuleManager.Schedule(overflow));
        }

        [Test]
        public void CancelRules_ByNameOrId()
        {
            var rule = MakeRule("delay_realtime", 9999);
            rule.name = "cancel_by_name";
            TriggerRuleManager.Schedule(rule);
            Assert.AreEqual(1, TriggerRuleManager.CancelRules(new[] { "cancel_by_name" }));

            var other = MakeRule("delay_realtime", 9999);
            other.name = "cancel_by_id";
            var id = TriggerRuleManager.Schedule(other);
            Assert.AreEqual(1, TriggerRuleManager.CancelRules(new[] { id }));
            Assert.AreEqual(0, TriggerRuleManager.ActiveCount);
        }

        // ── 域重载恢复（Schedule 真实序列化 → 只清内存 → Recover，照 PendingActionQueueTests 的播种思路；
        //     测试程序集不引 Newtonsoft，非法规则用裸 JSON 播种）──

        [Test]
        public void Recover_ValidRulesRestored_FromSessionState()
        {
            var rule = MakeRule("delay_realtime", 9999);
            rule.name = "restored_delay";
            TriggerRuleManager.Schedule(rule);

            // 模拟域重载：内存清空，SessionState 镜像留存
            TriggerRuleManager.ResetInMemoryForTest();
            Assert.AreEqual(0, TriggerRuleManager.ActiveCount);

            TriggerRuleManager.RecoverForTest();

            Assert.AreEqual(1, TriggerRuleManager.ActiveCount, "SessionState 镜像应恢复");
            Assert.AreEqual("restored_delay", TriggerRuleManager.RulesForTest()[0].name);
        }

        [Test]
        public void Recover_ConditionRuleKept_InvalidDropped()
        {
            // 合法条件规则走真实序列化
            var good = MakeRule("condition", 0, expr: "1 == 1");
            good.name = "good_cond";
            TriggerRuleManager.Schedule(good);

            // 非法条件规则过不了登记校验，只能以裸 JSON 播种（模拟旧版本/外部写入的残留）
            File.WriteAllText(TriggerRuleManager.PersistKey,
                File.ReadAllText(TriggerRuleManager.PersistKey).TrimEnd(']') +
                ",{\"id\":\"bad\",\"name\":\"bad_cond\",\"anchor_kind\":\"registration\"," +
                "\"anchor_frame\":0,\"anchor_time\":0,\"anchor_realtime\":0," +
                "\"trigger\":{\"type\":\"condition\",\"expr\":\"1 +\",\"every_frames\":1}," +
                "\"actions\":[{\"type\":\"log\",\"message\":\"x\"}],\"on_error\":\"abort_rest\"," +
                "\"fire_count\":0,\"last_fired_frame\":0,\"last_eval_frame\":-1,\"status\":\"active\"}]");

            TriggerRuleManager.ResetInMemoryForTest();
            TriggerRuleManager.RecoverForTest();

            var names = TriggerRuleManager.RulesForTest().Select(r => r.name).ToList();
            Assert.AreEqual(new List<string> { "good_cond" }, names, "合法条件规则保留，非法的被终结");
        }

        [Test]
        public void Recover_PlayAnchoredRuleOutsidePlay_Dropped()
        {
            // EditMode 测试中编辑器不在 play → play_start 锚规则无意义，恢复时丢弃。
            // 用真实 Schedule 路径构造（play 锚由 SeedPlayAnchorForTest 提供）
            TriggerRuleManager.SeedPlayAnchorForTest(Time.frameCount, 0, 0);
            var playRule = MakeRule("delay_frames", 999999);
            playRule.anchor_kind = "play_start";
            TriggerRuleManager.Schedule(playRule);

            TriggerRuleManager.ResetInMemoryForTest();
            TriggerRuleManager.RecoverForTest();

            Assert.AreEqual(0, TriggerRuleManager.ActiveCount);
        }

        [Test]
        public void Recover_FrameCounterReset_ReAnchorsDelayFrames()
        {
            // Time.frameCount 随域重载归零：模拟旧域的大帧号锚（未来帧号），
            // 恢复时应重锚到当前帧（延时重新计时），而不是等到新域跑到那个帧号
            var futureAnchor = Time.frameCount + 500;
            File.WriteAllText(TriggerRuleManager.PersistKey,
                "[{\"id\":\"seed_reset\",\"name\":\"reset_rule\",\"anchor_kind\":\"registration\"," +
                "\"anchor_frame\":" + futureAnchor + ",\"anchor_time\":0,\"anchor_realtime\":0," +
                "\"trigger\":{\"type\":\"delay_frames\",\"value\":30,\"every_frames\":1}," +
                "\"actions\":[{\"type\":\"log\",\"message\":\"x\"}],\"on_error\":\"abort_rest\"," +
                "\"fire_count\":0,\"last_fired_frame\":0,\"last_eval_frame\":-1,\"status\":\"active\"}]");

            TriggerRuleManager.RecoverForTest();

            var rule = TriggerRuleManager.RulesForTest().Single();
            Assert.AreEqual("reset_rule", rule.name);
            Assert.GreaterOrEqual(Time.frameCount, rule.anchor_frame, "旧域帧锚应被重锚到当前帧附近");
        }

        [Test]
        public void Recover_FrameCounterReset_ReAnchorsFrameIndexByRemainingDelta()
        {
            // frame_index 的绝对帧号在新计数下无意义:按"登记时的剩余量"在新域重等
            var futureAnchor = Time.frameCount + 500;
            File.WriteAllText(TriggerRuleManager.PersistKey,
                "[{\"id\":\"seed_fi\",\"name\":\"fi_rule\",\"anchor_kind\":\"registration\"," +
                "\"anchor_frame\":" + futureAnchor + ",\"anchor_time\":0,\"anchor_realtime\":0," +
                "\"trigger\":{\"type\":\"frame_index\",\"value\":" + (futureAnchor + 300) + ",\"every_frames\":1}," +
                "\"actions\":[{\"type\":\"log\",\"message\":\"x\"}],\"on_error\":\"abort_rest\"," +
                "\"fire_count\":0,\"last_fired_frame\":0,\"last_eval_frame\":-1,\"status\":\"active\"}]");

            TriggerRuleManager.RecoverForTest();

            var rule = TriggerRuleManager.RulesForTest().Single();
            Assert.AreEqual(Time.frameCount + 300, rule.trigger.value,
                "frame_index 应按登记剩余量(300 帧)在新域重锚");
        }

        [Test]
        public void Recover_FrameCounterReset_ClampsRepeatCooldownAndEvalGate()
        {
            // 旧域 last_fired_frame/last_eval_frame 大帧号进新域:repeat 冷却恒开、every_frames 门恒跳过
            var futureFrame = Time.frameCount + 40000;
            File.WriteAllText(TriggerRuleManager.PersistKey,
                "[{\"id\":\"cd\",\"name\":\"cd_rule\",\"anchor_kind\":\"registration\"," +
                "\"anchor_frame\":0,\"anchor_time\":0,\"anchor_realtime\":0," +
                "\"trigger\":{\"type\":\"condition\",\"expr\":\"true\",\"every_frames\":5}," +
                "\"repeat\":{\"count\":5,\"interval_frames\":6000}," +
                "\"actions\":[{\"type\":\"log\",\"message\":\"x\"}],\"on_error\":\"abort_rest\"," +
                "\"fire_count\":1,\"last_fired_frame\":" + futureFrame + ",\"last_eval_frame\":" + futureFrame + ",\"status\":\"active\"}]");

            TriggerRuleManager.RecoverForTest();

            var rule = TriggerRuleManager.RulesForTest().Single();
            Assert.LessOrEqual(rule.last_fired_frame, Time.frameCount, "repeat 冷却帧应钳入新域(不再恒开)");
            Assert.LessOrEqual(rule.last_eval_frame, Time.frameCount, "every_frames 评估帧应钳入新域(不再恒跳过)");
        }

        [Test]
        public void Schedule_PlayStartAnchorAfterFrameReset_RebasesToCurrentFrame()
        {
            // mid-play 重编译后登记 play_start 规则:锚带着旧域大帧号时,登记侧就应重基,
            // 而不是让 IsDue 等新域计数爬回旧域量级
            TriggerRuleManager.SeedPlayAnchorForTest(Time.frameCount + 30000, 0, 0);
            var rule = MakeRule("delay_frames", 30);
            rule.anchor_kind = "play_start";
            TriggerRuleManager.Schedule(rule);

            Assert.LessOrEqual(TriggerRuleManager.RulesForTest()[0].anchor_frame, Time.frameCount,
                "旧域 play 锚应被重基到当前帧");
        }

        [Test]
        public void ExitingPlayMode_RemovesOnlyPlayAnchoredRules()
        {
            TriggerRuleManager.SeedPlayAnchorForTest(Time.frameCount, 0, 0);
            var playRule = MakeRule("delay_frames", 100000);
            playRule.anchor_kind = "play_start";
            TriggerRuleManager.Schedule(playRule);

            var editRule = MakeRule("delay_realtime", 9999);
            editRule.name = "edit_anchored";
            TriggerRuleManager.Schedule(editRule);

            TriggerRuleManager.HandlePlayModeChangedForTest(PlayModeStateChange.ExitingPlayMode);

            var names = TriggerRuleManager.RulesForTest().Select(r => r.name).ToList();
            Assert.AreEqual(new List<string> { "edit_anchored" }, names);
        }

        // ── 条件求值（真值探针）──

        [Test]
        public void ConditionEvaluate_BooleanAndTruthiness()
        {
            Assert.IsTrue(TriggerRuleManager.EvaluateConditionForTest("1 == 1"));
            Assert.IsFalse(TriggerRuleManager.EvaluateConditionForTest("1 == 2"));
            // truthiness 规则与执行器一致：非空字符串真、空串假、非 0 数值真、0 假
            Assert.IsTrue(TriggerRuleManager.EvaluateConditionForTest("\"x\""));
            Assert.IsFalse(TriggerRuleManager.EvaluateConditionForTest("\"\""));
            Assert.IsTrue(TriggerRuleManager.EvaluateConditionForTest("3"));
            Assert.IsFalse(TriggerRuleManager.EvaluateConditionForTest("0"));
        }

        // ── 触发执行（动作序列 + on_error）──

        [Test]
#nullable enable
        public void Fire_ExecutesActions_AndReportsSuccess()
        {
            var rule = MakeRule("delay_realtime", 9999);
            rule.name = "fire_ok";
            rule.actions.Clear(); // MakeRule 带默认 log 动作，这里显式控制动作序列
            rule.actions.Add(new ActionSpec { type = "log", message = "fired!" });
            rule.actions.Add(new ActionSpec { type = "run_script", code = "var x = 1 + 1;" });

            TriggerFireResult? observed = null;
            Action<TriggerFireResult> handler = r => observed = r;
            TriggerRuleManager.OnRuleFired += handler;
            try
            {
                var payload = TriggerRuleManager.FireForTest(rule);

                Assert.IsTrue(payload.success);
                Assert.AreEqual(2, payload.actions.Count);
                Assert.IsTrue(payload.actions.All(a => a.ok));
                Assert.AreEqual(1, observed?.fire_count, "OnRuleFired 事件应携带结果");
            }
            finally
            {
                TriggerRuleManager.OnRuleFired -= handler;
            }
        }
#nullable restore

        [Test]
        public void Fire_ActionFailure_AbortsRemainingActions()
        {
            var rule = MakeRule("delay_realtime", 9999);
            rule.actions.Clear();
            // 失败源用 schedule 嵌套动作缺 trigger（登记校验抛错）：不打 Debug.LogError，
            // 避免触发 Unity TestRunnerApi 的 LogAssert 管制（run_tests 无过滤会跑到包内测试；
            // AntlrTestRunner 无此管制，但两边都绿才是真绿）。abort 语义与具体动作类型无关
            rule.actions.Add(new ActionSpec
            {
                type = "schedule",
                spec = new Dictionary<string, object> { ["name"] = "invalid_child" },
            });
            rule.actions.Add(new ActionSpec { type = "log", message = "should not run" });

            var payload = TriggerRuleManager.FireForTest(rule);

            Assert.IsFalse(payload.success);
            Assert.AreEqual(1, payload.actions.Count, "默认 on_error=abort_rest 应中止剩余动作");
            Assert.IsFalse(payload.actions[0].ok);
        }

        [Test]
        public void Fire_OnErrorContinue_RunsRemainingActions()
        {
            var rule = MakeRule("delay_realtime", 9999);
            rule.actions.Clear();
            rule.on_error = "continue";
            rule.actions.Add(new ActionSpec
            {
                type = "schedule",
                spec = new Dictionary<string, object> { ["name"] = "invalid_child" },
            });
            rule.actions.Add(new ActionSpec { type = "log", message = "still runs" });

            var payload = TriggerRuleManager.FireForTest(rule);

            Assert.AreEqual(2, payload.actions.Count, "on_error=continue 不应中止");
            Assert.IsFalse(payload.actions[0].ok);
            Assert.IsTrue(payload.actions[1].ok);
        }

        // ── spec 归一化（builtin 入口 / 嵌套 schedule 动作共用）──

        [Test]
        public void SpecFactory_NormalizesShorthands()
        {
            var dict = new Dictionary<string, object>
            {
                ["name"] = "normalized",
                ["anchor"] = "play_start",
                ["trigger"] = new Dictionary<string, object> { ["type"] = "delay_frames", ["value"] = 5 },
                ["actions"] = new object[]
                {
                    "pause_editor",
                    new Dictionary<string, object> { ["type"] = "log", ["message"] = "m" },
                },
            };

            var spec = TriggerRuleSpecFactory.FromObject(dict);

            Assert.AreEqual("play_start", spec.anchor_kind);
            Assert.AreEqual(2, spec.actions.Count);
            Assert.AreEqual("pause_editor", spec.actions[0].type, "字符串动作应归一化为 type");
            Assert.AreEqual("log", spec.actions[1].type);
            Assert.AreEqual("m", spec.actions[1].message);
            Assert.AreEqual(5.0, spec.trigger.value);
        }

        [Test]
        public void SpecFactory_SingleStringActions_Wrapped()
        {
            var dict = new Dictionary<string, object>
            {
                ["trigger"] = new Dictionary<string, object> { ["type"] = "delay_frames", ["value"] = 1 },
                ["actions"] = "stop_play",
            };

            var spec = TriggerRuleSpecFactory.FromObject(dict);

            Assert.AreEqual(1, spec.actions.Count);
            Assert.AreEqual("stop_play", spec.actions[0].type);
        }

        // ── 辅助 ──

#nullable enable
        private static TriggerRuleSpec MakeRule(string triggerType, double value, string? expr = null)
        {
            return new TriggerRuleSpec
            {
                name = "test_rule",
                trigger = new TriggerSpec { type = triggerType, value = value, expr = expr },
                actions = { new ActionSpec { type = "log", message = "tick" } },
            };
        }
#nullable restore
    }
}
#endif
