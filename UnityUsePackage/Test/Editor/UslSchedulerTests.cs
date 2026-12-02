#nullable enable
#if UNITY_EDITOR
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityUse.Usl;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UslScheduler 调度测试（编辑模式，手动 Tick——确定性驱动"帧"）。
    /// 覆盖：click 跨 2 帧的帧语义、repeat、默认早停 + 错误行号、? 容忍续跑、! 编辑态失败关闭、
    /// wait 帧数、abort 清理不变量（拖拽中途补发 endDrag）、超时。
    /// 编辑模式射线验证降级（照 click_ui 语义），Play 模式的遮挡路径由狗食流程覆盖。
    /// </summary>
    [TestFixture]
    public class UslSchedulerTests
    {
        private GameObject _canvasGo = null!;
        private GameObject _esGo = null!;
        private GameObject _buttonGo = null!;
        private Button _button = null!;
        private int _clickCount;

        [SetUp]
        public void SetUp()
        {
            // 防御性调度器重置（2026-11-19 基准侧反馈的隔离缺陷）：上一测试若在 TearDown 前
            // 抛异常会绕过 TearDown 的兜底清理，单例运行态泄漏给本测试。TearDown 兜底的
            // 前置镜像，幂等（idle 时无操作）
            if (UslScheduler.Instance.IsRunning)
            {
                UslScheduler.Instance.RequestAbort();
                UslScheduler.Instance.Tick();
            }
            // 真实 Test Runner(UTF EditMode)复用夹具实例——所有可变实例状态必须在 SetUp 重置
            // (headless 反射跑测器每测试新建实例,掩盖过这个依赖)
            _clickCount = 0;
            // 不用 HideAndDontSave：隐藏根不进场景枚举，SceneAddress 寻址不到（UslTargetResolver 改走 SceneAddress）
            _canvasGo = new GameObject("UslTestCanvas", typeof(Canvas));
            _canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _esGo = new GameObject("UslTestES", typeof(EventSystem), typeof(StandaloneInputModule));

            _buttonGo = new GameObject("UslTestButton", typeof(RectTransform), typeof(Image), typeof(Button));
            _buttonGo.transform.SetParent(_canvasGo.transform, false);
            var rt = (RectTransform)_buttonGo.transform;
            rt.sizeDelta = new Vector2(200, 100);
            rt.anchoredPosition = Vector2.zero;
            _button = _buttonGo.GetComponent<Button>();

            Canvas.ForceUpdateCanvases();
        }

        [TearDown]
        public void TearDown()
        {
            // 兜底：任何测试遗留的运行态在此终止（单飞静态实例必须干净交给下一个测试）
            if (UslScheduler.Instance.IsRunning)
            {
                UslScheduler.Instance.RequestAbort();
                UslScheduler.Instance.Tick();
            }
            Object.DestroyImmediate(_buttonGo);
            Object.DestroyImmediate(_canvasGo);
            Object.DestroyImmediate(_esGo);
        }

        /// <summary>提交脚本并手动 Tick 到终态（编辑模式确定性驱动）。</summary>
        private UslRunSnapshot RunToTerminal(string source, double timeoutSec = 30, int maxTicks = 5000)
        {
            var (timeline, errors) = UslDriver.Parse(source);
            Assert.IsEmpty(errors, "脚本应可解析: " + string.Join("; ", errors.ConvertAll(e => e.Message)));

            var ok = UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = timeoutSec }, null, out var reject);
            Assert.IsTrue(ok, reject);

            var ticks = 0;
            while (UslScheduler.Instance.IsRunning && ticks++ < maxTicks)
                UslScheduler.Instance.Tick();
            Assert.IsFalse(UslScheduler.Instance.IsRunning, "超出 Tick 上限（疑似死循环）");
            return UslScheduler.Instance.Snapshot;
        }

        private void ListenClicks() => _button.onClick.AddListener(() => _clickCount++);

        // ── 帧语义 ──

        [Test]
        public void Click_SpansTwoFrames()
        {
            ListenClicks();
            var (timeline, errors) = UslDriver.Parse("click UslTestCanvas/UslTestButton");
            Assert.IsEmpty(errors);
            UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 30 }, null, out _);

            UslScheduler.Instance.Tick();
            Assert.AreEqual(0, _clickCount, "第 1 帧只就位（指针落点防护：teleport 后隔帧再按下）");
            Assert.IsTrue(UslScheduler.Instance.IsRunning);

            UslScheduler.Instance.Tick();
            Assert.AreEqual(0, _clickCount, "第 2 帧只应有 down（物理真实：down/up 分帧）");
            Assert.IsTrue(UslScheduler.Instance.IsRunning);

            UslScheduler.Instance.Tick();
            Assert.AreEqual(1, _clickCount, "第 3 帧 up+click");
        }

        [Test]
        public void Repeat_ClicksThreeTimes()
        {
            ListenClicks();
            var snap = RunToTerminal("repeat 3 click UslTestCanvas/UslTestButton");
            Assert.AreEqual("completed", snap.status);
            Assert.AreEqual("end", snap.finished_reason);
            Assert.AreEqual(3, _clickCount);
            Assert.IsTrue(snap.input_state_clean == true, "退出清理不变量");
        }

        // ── 早停 / 容忍 / 严格 ──

        [Test]
        public void MissingTarget_EarlyStop_WithErrorLine()
        {
            ListenClicks();
            var snap = RunToTerminal("click UslTestCanvas/Nope\nclick UslTestCanvas/UslTestButton");
            Assert.AreEqual("failed", snap.status);
            Assert.AreEqual("step_failed", snap.finished_reason);
            Assert.AreEqual(1, snap.error!.line, "错误应指向第 1 行");
            Assert.AreEqual("click", snap.error.verb);
            Assert.AreEqual(0, _clickCount, "早停：后续行不执行");
            Assert.IsTrue(snap.input_state_clean == true);
        }

        [Test]
        public void Tolerant_Continues_And_RecordsFailure()
        {
            ListenClicks();
            var snap = RunToTerminal("click? UslTestCanvas/Nope\nclick UslTestCanvas/UslTestButton");
            Assert.AreEqual("completed", snap.status, "? 行失败降级为警告，继续执行");
            Assert.AreEqual(1, _clickCount);
            Assert.AreEqual(1, snap.failures.Count, "降级行记录在案");
            StringAssert.Contains("line 1", snap.failures[0]);
        }

        [Test]
        public void Strict_EditMode_FailsClosed()
        {
            // 编辑模式射线不可用：! 应失败关闭（对齐 click_ui --require-hit 语义）
            var snap = RunToTerminal("click! UslTestCanvas/UslTestButton");
            Assert.AreEqual("failed", snap.status);
            StringAssert.Contains("raycast", snap.error!.message);
        }

        // ── 等待 ──

        [Test]
        public void Wait3Frames_ConsumesExactly()
        {
            var (timeline, _) = UslDriver.Parse("wait 3f");
            UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 30 }, null, out _);

            for (var i = 0; i < 3; i++)
            {
                UslScheduler.Instance.Tick();
                Assert.IsTrue(UslScheduler.Instance.IsRunning, $"第 {i + 1} tick 后仍在等待");
            }
            UslScheduler.Instance.Tick();   // 第 4 tick：3 帧等待结束 + 尾部行间隔（仍占用）
            UslScheduler.Instance.Tick();   // 第 5 tick：迭代器完成 → 终态（完成 tick）
            Assert.IsFalse(UslScheduler.Instance.IsRunning);
            Assert.AreEqual("completed", UslScheduler.Instance.Snapshot.status);
        }

        // ── abort 清理不变量 ──

        private class DragRecorder : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            public int Begin, Move, End;
            public void OnBeginDrag(PointerEventData e) => Begin++;
            public void OnDrag(PointerEventData e) => Move++;
            public void OnEndDrag(PointerEventData e) => End++;
        }

        [Test]
        public void AbortDuringDrag_ReleasesHeldInput()
        {
            var slotA = NewSlot("SlotA", -100);
            var slotB = NewSlot("SlotB", 100);
            var recorder = slotA.AddComponent<DragRecorder>();

            var (timeline, _) = UslDriver.Parse("drag UslTestCanvas/SlotA -> UslTestCanvas/SlotB over 50f");
            UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 30 }, null, out _);

            UslScheduler.Instance.Tick();              // 就位帧（指针落点防护）
            UslScheduler.Instance.Tick();              // drag begin
            Assert.AreEqual(1, recorder.Begin, "down+beginDrag 已发生");
            for (var i = 0; i < 10; i++) UslScheduler.Instance.Tick();
            Assert.Greater(recorder.Move, 0, "插值移动进行中");
            Assert.IsTrue(UslScheduler.Instance.IsRunning);

            UslScheduler.Instance.RequestAbort();
            UslScheduler.Instance.Tick();
            var snap = UslScheduler.Instance.Snapshot;
            Assert.AreEqual("aborted", snap.status);
            Assert.AreEqual(1, recorder.End, "清理不变量：拖拽中止补发 endDrag");
            Assert.IsTrue(snap.input_state_clean == true);

            Object.DestroyImmediate(slotA);
            Object.DestroyImmediate(slotB);
        }

        private GameObject NewSlot(string name, float x)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_canvasGo.transform, false);
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(80, 80);
            rt.anchoredPosition = new Vector2(x, 0);
            Canvas.ForceUpdateCanvases();
            return go;
        }

        // ── 超时 ──

        [Test]
        public void Timeout_Fails()
        {
            var (timeline, _) = UslDriver.Parse("wait 1000f");
            UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 0.05 }, null, out _);

            Thread.Sleep(80);
            UslScheduler.Instance.Tick();
            var snap = UslScheduler.Instance.Snapshot;
            Assert.AreEqual("failed", snap.status);
            Assert.AreEqual("timeout", snap.finished_reason);
        }

        // ── 单飞 ──

        [Test]
        public void SingleFlight_SecondSubmitRejected()
        {
            var (timeline, _) = UslDriver.Parse("wait 50f");
            Assert.IsTrue(UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 30 }, null, out _));

            var rejected = !UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 30 }, null, out var reason);
            Assert.IsTrue(rejected);
            StringAssert.Contains("single-flight", reason);
        }

        // ── click 按钮修饰形态（2026-10 修复：修饰分支曾吞掉/覆写目标参数） ──

        [Test]
        public void Click_LeftModifier_DoesNotSwallowTarget()
        {
            ListenClicks();
            var snap = RunToTerminal("click left UslTestCanvas/UslTestButton");
            Assert.AreEqual("completed", snap.status, "修复前:修饰分支 i++ 吞掉目标 → click: no target");
            Assert.AreEqual(1, _clickCount);
        }

        [Test]
        public void Click_RightModifier_ParsesTarget()
        {
            ListenClicks();
            var snap = RunToTerminal("click right UslTestCanvas/UslTestButton");
            Assert.AreEqual("completed", snap.status);
            Assert.IsEmpty(snap.failures);
            Assert.AreEqual(0, _clickCount, "右键不触发 onClick（uGUI Button 只响应左键）");
        }

        [Test]
        public void Click_TrailingButtonModifier_KeepsTarget()
        {
            ListenClicks();
            var snap = RunToTerminal("click UslTestCanvas/UslTestButton right");
            Assert.AreEqual("completed", snap.status, "修复前:target 被覆写成路径 'right'");
            Assert.IsEmpty(snap.failures);
            Assert.AreEqual(0, _clickCount);
        }

        // ── wait-until-log 裸词 filter（2026-10 修复：IDENT 分支曾不可达 → internal） ──

        [Test]
        public void WaitUntilLog_BareWordFilter_Completes()
        {
            var (timeline, _) = UslDriver.Parse("wait-until-log UIS_WAITLOG_MARKER_42");
            var env = UslRunEnvironment.Create();
            Debug.Log("UIS_WAITLOG_MARKER_42");   // env 订阅开始后的日志才会被捕获
            Assert.IsTrue(UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                env, new UslRunOptions { TimeoutSec = 5 }, null, out _));
            while (UslScheduler.Instance.IsRunning)
                UslScheduler.Instance.Tick();

            var snap = UslScheduler.Instance.Snapshot;
            Assert.AreEqual("completed", snap.status, "裸词 filter 应与引号形态同义（修复前:no filter internal）");
            Assert.IsNull(snap.error);
        }

        // ── wait-until-log 自匹配排除（2026-10 修复：步骤回显含过滤词原文，曾致任何 wait 瞬时完成） ──

        [Test]
        public void WaitUntilLog_StepEchoExcluded_TimesOutAsWaitFailed()
        {
            // 实测 bug：驱动把每条动作回显成 Console 日志（[USL] … L1: wait-until-log X timeout …），
            // 回显本身是"脚本开始后"的日志且含过滤词原文 → 轮询立即命中自身 → completed，
            // 文档承诺的 wait_failed 不可达。修复后回显被排除 → 必然超时。
            // 注意：wait 超时走墙钟，timeout 500ms 控制测试时长；提交级 TimeoutSec=10 兜底死循环。
            // 100ms 曾在全量套件重载下漂移（2026-11-19 基准反馈：536 套件 20.3s 轮 4-5 败、
            // 轻载轮全绿——墙钟断言的负载竞态）；500ms 保确定性，测试时长仍亚秒级
            var (timeline, errors) = UslDriver.Parse("wait-until-log \"NO_SUCH_MARKER_XYZ\" timeout 500ms");
            Assert.IsEmpty(errors);
            Assert.IsTrue(UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                UslRunEnvironment.Create(), new UslRunOptions { TimeoutSec = 10 }, null, out _));
            while (UslScheduler.Instance.IsRunning)
                UslScheduler.Instance.Tick();

            var snap = UslScheduler.Instance.Snapshot;
            Assert.AreEqual("failed", snap.status, "修复前：回显自匹配 → completed");
            Assert.AreEqual("wait_failed", snap.finished_reason);
            StringAssert.Contains("NO_SUCH_MARKER_XYZ", snap.error!.message);
        }

        [Test]
        public void WaitUntilLog_LogVerbOutput_StillMatches()
        {
            // 排除面只限步骤回显：log 动词输出（[USL] {消息}）必须保持可匹配——
            // examples.md 示例 #4 与编排范式依赖 log → wait-until-log 链。
            var snap = RunToTerminal("log \"USL_WAITLOG_OK_MARKER\"\nwait-until-log \"USL_WAITLOG_OK_MARKER\" timeout 5s");
            Assert.AreEqual("completed", snap.status, "log 动词输出应命中（回显排除后它才是唯一匹配来源）");
            Assert.IsNull(snap.error);
        }

        [Test]
        public void WaitUntilLog_ExclusionIsExactEchoMatch()
        {
            // 过滤逻辑单元级：排除集按回显原文逐字排除（时间戳就在原文里，免模式重建）；
            // 非回显日志照常子串匹配，过滤词本身不出现在排除判定里。
            var env = UslRunEnvironment.Create();
            try
            {
                var echo = "[USL] 10:17:56.877 L1: wait-until-log NO_SUCH_MARKER_XYZ timeout 2s";
                env.ExcludeLogFromWait(echo);
                Debug.Log(echo);   // 模拟驱动步骤回显（env 订阅开始后捕获）
                Assert.IsFalse(env.LogContains("NO_SUCH_MARKER_XYZ", 0), "回显原文应被逐字排除");

                Debug.Log("game logic wrote NO_SUCH_MARKER_XYZ done");   // 真实日志不受影响
                Assert.IsTrue(env.LogContains("NO_SUCH_MARKER_XYZ", 0));
                Assert.IsFalse(env.LogContains("NEVER_WRITTEN_ANYWHERE", 0));
            }
            finally { env.Dispose(); }
        }

        // ── drag over Nms 单位折算（2026-10 修复:ms 曾被当秒 → 步数 ×60） ──

        [Test]
        public void Drag_OverMilliseconds_ConvertsToFrames()
        {
            var slotA = NewSlot("MsSlotA", -100);
            var slotB = NewSlot("MsSlotB", 100);
            var recorder = slotA.AddComponent<DragRecorder>();

            var snap = RunToTerminal("drag UslTestCanvas/MsSlotA -> UslTestCanvas/MsSlotB over 500ms");
            Assert.AreEqual("completed", snap.status);
            Assert.AreEqual(1, recorder.End, "拖拽完整收尾");
            Assert.That(recorder.Move, Is.InRange(25, 35), "500ms ≈ 30 帧（60fps 折算）；修复前按秒算出 30000 步");

            Object.DestroyImmediate(slotA);
            Object.DestroyImmediate(slotB);
        }

        // ── 失败去重随运行重置（2026-10 修复:_lastFailureLine 曾跨运行驻留） ──

        [Test]
        public void FailureDedup_ResetsBetweenRuns()
        {
            ListenClicks();
            var first = RunToTerminal("click? UslTestCanvas/Nope");
            Assert.AreEqual("completed", first.status);
            Assert.AreEqual(1, first.failures.Count, "第一轮:降级行记录在案");

            var second = RunToTerminal("click? UslTestCanvas/Nope");
            Assert.AreEqual("completed", second.status);
            Assert.AreEqual(1, second.failures.Count, "第二轮同行号失败不应被上一轮的去重状态吞掉");
        }

        // ── 动作动词(2026-10 批次):执行语义 ──

        [Test]
        public void LogVerb_InfoLevel_Completes()
        {
            var snap = RunToTerminal("log \"scheduler log test\"");
            Assert.AreEqual("completed", snap.status);
            Assert.IsEmpty(snap.failures);
        }

        [Test]
        public void EditorActionVerbs_WithoutHook_FailWithGuidance()
        {
            // headless 无编辑器宿主:钩子 null → 失败收口带 `?` 指引
            var savedHook = UnityUse.Usl.UslEditorHooks.RunEditorAction;
            UnityUse.Usl.UslEditorHooks.RunEditorAction = null;
            try
            {
                var snap = RunToTerminal("stop_play");
                Assert.AreEqual("failed", snap.status);
                StringAssert.Contains("editor-only", snap.error!.message);
            }
            finally { UnityUse.Usl.UslEditorHooks.RunEditorAction = savedHook; }
        }

        [Test]
        public void EditorActionVerbs_WithHook_ResultFlowsThroughSeverity()
        {
            var savedHook = UnityUse.Usl.UslEditorHooks.RunEditorAction;
            var seen = new System.Collections.Generic.List<string>();
            UnityUse.Usl.UslEditorHooks.RunEditorAction = (verb, args) =>
            {
                seen.Add(verb);
                return UnityUse.Usl.UslResult.Ok();
            };
            try
            {
                var snap = RunToTerminal("pause_editor true\nprofiler_stop");
                Assert.AreEqual("completed", snap.status);
                CollectionAssert.AreEqual(new[] { "pause_editor", "profiler_stop" }, seen);
            }
            finally { UnityUse.Usl.UslEditorHooks.RunEditorAction = savedHook; }

            // NU-137：信息性回执（screenshot 的输出路径/捕获任务号）进快照 note——
            // 不参与严重度裁决、不进 failures，与 raycast-skip 的一次性 note 共存（追加）
            UnityUse.Usl.UslEditorHooks.RunEditorAction = (verb, args) =>
                UnityUse.Usl.UslResult.Ok(detail: "screenshot -> Temp/x.png (capture task runtests_t1; backend receipt)");
            try
            {
                var snapD = RunToTerminal("screenshot \"Temp/x.png\"");
                Assert.AreEqual("completed", snapD.status);
                Assert.IsEmpty(snapD.failures, "成功动词的回执不是失败");
                StringAssert.Contains("capture task runtests_t1", snapD.note!, "回执进快照 note");
            }
            finally { UnityUse.Usl.UslEditorHooks.RunEditorAction = savedHook; }

            // 失败传播:`?` 降级记录
            UnityUse.Usl.UslEditorHooks.RunEditorAction = (verb, args) =>
                UnityUse.Usl.UslResult.Fail("boom");
            try
            {
                var snap2 = RunToTerminal("stop_play?");
                Assert.AreEqual("completed", snap2.status);
                Assert.AreEqual(1, snap2.failures.Count);
                StringAssert.Contains("boom", snap2.failures[0]);
            }
            finally { UnityUse.Usl.UslEditorHooks.RunEditorAction = savedHook; }
        }

        // ── wait-until-true(2026-10 批次):fake env 三态 + 真实表达式 ──

        private sealed class FakeCondEnv : IUslEnvironment
        {
            public int Calls;
            public int TrueAfter = int.MaxValue;      // 第 N 次调用起为真
            public string? FailWith;                   // 非空 = 求值失败
            private double _fakeSec;                   // 假时钟:每次读取 +10ms(手动 Tick 不走墙钟)
            public double NowSeconds() => _fakeSec += 0.01;
            public bool IsTargetActive(string path) => false;
            public void ExcludeLogFromWait(string message) { }
            public bool LogContains(string filter, double sinceSeconds) => false;
            public void Dispose() { }
            public bool EvalCondition(string expr, out string? error)
            {
                Calls++;
                error = FailWith;
                return error == null && Calls >= TrueAfter;
            }
        }

        private UslRunSnapshot RunWithEnv(string source, IUslEnvironment env)
        {
            var (timeline, errors) = UslDriver.Parse(source);
            Assert.IsEmpty(errors, string.Join("; ", errors.ConvertAll(e => e.Message)));
            var ok = UslScheduler.Instance.TrySubmit(timeline!, new UslBackendDispatch(),
                env, new UslRunOptions { TimeoutSec = 30 }, null, out var reject);
            Assert.IsTrue(ok, reject);
            var ticks = 0;
            while (UslScheduler.Instance.IsRunning && ticks++ < 2000)
                UslScheduler.Instance.Tick();
            Assert.IsFalse(UslScheduler.Instance.IsRunning, "超出 Tick 上限");
            return UslScheduler.Instance.Snapshot;
        }

        [Test]
        public void WaitUntilTrue_TrueAfterNCalls_Completes()
        {
            var env = new FakeCondEnv { TrueAfter = 5 };
            var snap = RunWithEnv("wait-until-true \"counter > 3\" timeout 5s\nlog \"proceed\"", env);
            Assert.AreEqual("completed", snap.status);
            Assert.GreaterOrEqual(env.Calls, 5, "应至少轮询到翻真");
        }

        [Test]
        public void WaitUntilTrue_NeverTrue_TimesOutAsWaitFailed()
        {
            var env = new FakeCondEnv();
            var snap = RunWithEnv("wait-until-true \"false forever\" timeout 2s", env);
            Assert.AreEqual("failed", snap.status);
            Assert.AreEqual("wait_failed", snap.finished_reason);
            StringAssert.Contains("never became true", snap.error!.message);
        }

        [Test]
        public void WaitUntilTrue_Tolerant_DowngradesTimeout()
        {
            var env = new FakeCondEnv();
            var snap = RunWithEnv("wait-until-true? \"nope\" timeout 2s", env);
            Assert.AreEqual("completed", snap.status);
            Assert.AreEqual(1, snap.failures.Count);
        }

        [Test]
        public void WaitUntilTrue_EvalError_StepFailedWithRemedy()
        {
            var env = new FakeCondEnv { FailWith = "expression parse error: token '~'" };
            var snap = RunWithEnv("wait-until-true \"a ~ b\"", env);
            Assert.AreEqual("failed", snap.status);
            Assert.AreEqual("step_failed", snap.finished_reason);
            StringAssert.Contains("parse error", snap.error!.message);
            StringAssert.Contains("execute_script", snap.error!.remedy ?? "", "补救指向应建议 execute_script 验证");
        }

        [Test]
        public void WaitUntilTrue_RealUcmdExpression_EndToEnd()
        {
            // 真实 UCMD 表达式:立即为真
            var snap = RunToTerminal("wait-until-true \"1 + 1 == 2\" timeout 5s");
            Assert.AreEqual("completed", snap.status);
        }

        [Test]
        public void ScreenshotVerb_PlayerFallback_CompletesInEditMode()
        {
            // 编辑态验证 player 兜底路径（钩子置 null 走 ScreenCapture，不经编辑器 GameView
            // 捕获——此前漏清钩子导致在 -nographics 下落进 ScreenshotCommands.GetGameView()
            // 触发 "No graphic device" Error）；真实落盘由活体冒烟覆盖
            var savedHook = UnityUse.Usl.UslEditorHooks.RunEditorAction;
            UnityUse.Usl.UslEditorHooks.RunEditorAction = null;
            try
            {
                var snap = RunToTerminal("screenshot? \"Temp/usl_player_fallback_test.png\"");
                Assert.AreEqual("completed", snap.status);
            }
            finally { UnityUse.Usl.UslEditorHooks.RunEditorAction = savedHook; }
        }
    }
}
#endif
