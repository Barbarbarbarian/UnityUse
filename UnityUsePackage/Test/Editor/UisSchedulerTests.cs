#if UNITY_EDITOR
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityUse.InputScript;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// InputScriptScheduler 调度测试（编辑模式，手动 Tick——确定性驱动"帧"）。
    /// 覆盖：click 跨 2 帧的帧语义、repeat、默认早停 + 错误行号、? 容忍续跑、! 编辑态失败关闭、
    /// wait 帧数、abort 清理不变量（拖拽中途补发 endDrag）、超时。
    /// 编辑模式射线验证降级（照 click_ui 语义），Play 模式的遮挡路径由狗食流程覆盖。
    /// </summary>
    [TestFixture]
    public class UisSchedulerTests
    {
        private GameObject _canvasGo = null!;
        private GameObject _esGo = null!;
        private GameObject _buttonGo = null!;
        private Button _button = null!;
        private int _clickCount;

        [SetUp]
        public void SetUp()
        {
            // 真实 Test Runner(UTF EditMode)复用夹具实例——所有可变实例状态必须在 SetUp 重置
            // (headless 反射跑测器每测试新建实例,掩盖过这个依赖)
            _clickCount = 0;
            // 不用 HideAndDontSave：隐藏根不进场景枚举，SceneAddress 寻址不到（UisTargetResolver 改走 SceneAddress）
            _canvasGo = new GameObject("UisTestCanvas", typeof(Canvas));
            _canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _esGo = new GameObject("UisTestES", typeof(EventSystem), typeof(StandaloneInputModule));

            _buttonGo = new GameObject("UisTestButton", typeof(RectTransform), typeof(Image), typeof(Button));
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
            if (InputScriptScheduler.Instance.IsRunning)
            {
                InputScriptScheduler.Instance.RequestAbort();
                InputScriptScheduler.Instance.Tick();
            }
            Object.DestroyImmediate(_buttonGo);
            Object.DestroyImmediate(_canvasGo);
            Object.DestroyImmediate(_esGo);
        }

        /// <summary>提交脚本并手动 Tick 到终态（编辑模式确定性驱动）。</summary>
        private UisRunSnapshot RunToTerminal(string source, double timeoutSec = 30, int maxTicks = 5000)
        {
            var (timeline, errors) = UisDriver.Parse(source);
            Assert.IsEmpty(errors, "脚本应可解析: " + string.Join("; ", errors.ConvertAll(e => e.Message)));

            var ok = InputScriptScheduler.Instance.TrySubmit(timeline!, new UisBackendDispatch(),
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = timeoutSec }, null, out var reject);
            Assert.IsTrue(ok, reject);

            var ticks = 0;
            while (InputScriptScheduler.Instance.IsRunning && ticks++ < maxTicks)
                InputScriptScheduler.Instance.Tick();
            Assert.IsFalse(InputScriptScheduler.Instance.IsRunning, "超出 Tick 上限（疑似死循环）");
            return InputScriptScheduler.Instance.Snapshot;
        }

        private void ListenClicks() => _button.onClick.AddListener(() => _clickCount++);

        // ── 帧语义 ──

        [Test]
        public void Click_SpansTwoFrames()
        {
            ListenClicks();
            var (timeline, errors) = UisDriver.Parse("click UisTestCanvas/UisTestButton");
            Assert.IsEmpty(errors);
            InputScriptScheduler.Instance.TrySubmit(timeline!, new UisBackendDispatch(),
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out _);

            InputScriptScheduler.Instance.Tick();
            Assert.AreEqual(0, _clickCount, "第 1 帧只就位（指针落点防护：teleport 后隔帧再按下）");
            Assert.IsTrue(InputScriptScheduler.Instance.IsRunning);

            InputScriptScheduler.Instance.Tick();
            Assert.AreEqual(0, _clickCount, "第 2 帧只应有 down（物理真实：down/up 分帧）");
            Assert.IsTrue(InputScriptScheduler.Instance.IsRunning);

            InputScriptScheduler.Instance.Tick();
            Assert.AreEqual(1, _clickCount, "第 3 帧 up+click");
        }

        [Test]
        public void Repeat_ClicksThreeTimes()
        {
            ListenClicks();
            var snap = RunToTerminal("repeat 3 click UisTestCanvas/UisTestButton");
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
            var snap = RunToTerminal("click UisTestCanvas/Nope\nclick UisTestCanvas/UisTestButton");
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
            var snap = RunToTerminal("click? UisTestCanvas/Nope\nclick UisTestCanvas/UisTestButton");
            Assert.AreEqual("completed", snap.status, "? 行失败降级为警告，继续执行");
            Assert.AreEqual(1, _clickCount);
            Assert.AreEqual(1, snap.failures.Count, "降级行记录在案");
            StringAssert.Contains("line 1", snap.failures[0]);
        }

        [Test]
        public void Strict_EditMode_FailsClosed()
        {
            // 编辑模式射线不可用：! 应失败关闭（对齐 click_ui --require-hit 语义）
            var snap = RunToTerminal("click! UisTestCanvas/UisTestButton");
            Assert.AreEqual("failed", snap.status);
            StringAssert.Contains("raycast", snap.error!.message);
        }

        // ── 等待 ──

        [Test]
        public void Wait3Frames_ConsumesExactly()
        {
            var (timeline, _) = UisDriver.Parse("wait 3f");
            InputScriptScheduler.Instance.TrySubmit(timeline!, new UisBackendDispatch(),
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out _);

            for (var i = 0; i < 3; i++)
            {
                InputScriptScheduler.Instance.Tick();
                Assert.IsTrue(InputScriptScheduler.Instance.IsRunning, $"第 {i + 1} tick 后仍在等待");
            }
            InputScriptScheduler.Instance.Tick();   // 第 4 tick：3 帧等待结束 + 尾部行间隔（仍占用）
            InputScriptScheduler.Instance.Tick();   // 第 5 tick：迭代器完成 → 终态（完成 tick）
            Assert.IsFalse(InputScriptScheduler.Instance.IsRunning);
            Assert.AreEqual("completed", InputScriptScheduler.Instance.Snapshot.status);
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

            var (timeline, _) = UisDriver.Parse("drag UisTestCanvas/SlotA -> UisTestCanvas/SlotB over 50f");
            InputScriptScheduler.Instance.TrySubmit(timeline!, new UisBackendDispatch(),
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out _);

            InputScriptScheduler.Instance.Tick();              // 就位帧（指针落点防护）
            InputScriptScheduler.Instance.Tick();              // drag begin
            Assert.AreEqual(1, recorder.Begin, "down+beginDrag 已发生");
            for (var i = 0; i < 10; i++) InputScriptScheduler.Instance.Tick();
            Assert.Greater(recorder.Move, 0, "插值移动进行中");
            Assert.IsTrue(InputScriptScheduler.Instance.IsRunning);

            InputScriptScheduler.Instance.RequestAbort();
            InputScriptScheduler.Instance.Tick();
            var snap = InputScriptScheduler.Instance.Snapshot;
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
            var (timeline, _) = UisDriver.Parse("wait 1000f");
            InputScriptScheduler.Instance.TrySubmit(timeline!, new UisBackendDispatch(),
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 0.05 }, null, out _);

            Thread.Sleep(80);
            InputScriptScheduler.Instance.Tick();
            var snap = InputScriptScheduler.Instance.Snapshot;
            Assert.AreEqual("failed", snap.status);
            Assert.AreEqual("timeout", snap.finished_reason);
        }

        // ── 单飞 ──

        [Test]
        public void SingleFlight_SecondSubmitRejected()
        {
            var (timeline, _) = UisDriver.Parse("wait 50f");
            Assert.IsTrue(InputScriptScheduler.Instance.TrySubmit(timeline!, new UisBackendDispatch(),
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out _));

            var rejected = !InputScriptScheduler.Instance.TrySubmit(timeline!, new UisBackendDispatch(),
                UisRunEnvironment.Create(), new UisRunOptions { TimeoutSec = 30 }, null, out var reason);
            Assert.IsTrue(rejected);
            StringAssert.Contains("single-flight", reason);
        }

        // ── click 按钮修饰形态（2026-10 修复：修饰分支曾吞掉/覆写目标参数） ──

        [Test]
        public void Click_LeftModifier_DoesNotSwallowTarget()
        {
            ListenClicks();
            var snap = RunToTerminal("click left UisTestCanvas/UisTestButton");
            Assert.AreEqual("completed", snap.status, "修复前:修饰分支 i++ 吞掉目标 → click: no target");
            Assert.AreEqual(1, _clickCount);
        }

        [Test]
        public void Click_RightModifier_ParsesTarget()
        {
            ListenClicks();
            var snap = RunToTerminal("click right UisTestCanvas/UisTestButton");
            Assert.AreEqual("completed", snap.status);
            Assert.IsEmpty(snap.failures);
            Assert.AreEqual(0, _clickCount, "右键不触发 onClick（uGUI Button 只响应左键）");
        }

        [Test]
        public void Click_TrailingButtonModifier_KeepsTarget()
        {
            ListenClicks();
            var snap = RunToTerminal("click UisTestCanvas/UisTestButton right");
            Assert.AreEqual("completed", snap.status, "修复前:target 被覆写成路径 'right'");
            Assert.IsEmpty(snap.failures);
            Assert.AreEqual(0, _clickCount);
        }

        // ── wait-until-log 裸词 filter（2026-10 修复：IDENT 分支曾不可达 → internal） ──

        [Test]
        public void WaitUntilLog_BareWordFilter_Completes()
        {
            var (timeline, _) = UisDriver.Parse("wait-until-log UIS_WAITLOG_MARKER_42");
            var env = UisRunEnvironment.Create();
            Debug.Log("UIS_WAITLOG_MARKER_42");   // env 订阅开始后的日志才会被捕获
            Assert.IsTrue(InputScriptScheduler.Instance.TrySubmit(timeline!, new UisBackendDispatch(),
                env, new UisRunOptions { TimeoutSec = 5 }, null, out _));
            while (InputScriptScheduler.Instance.IsRunning)
                InputScriptScheduler.Instance.Tick();

            var snap = InputScriptScheduler.Instance.Snapshot;
            Assert.AreEqual("completed", snap.status, "裸词 filter 应与引号形态同义（修复前:no filter internal）");
            Assert.IsNull(snap.error);
        }

        // ── drag over Nms 单位折算（2026-10 修复:ms 曾被当秒 → 步数 ×60） ──

        [Test]
        public void Drag_OverMilliseconds_ConvertsToFrames()
        {
            var slotA = NewSlot("MsSlotA", -100);
            var slotB = NewSlot("MsSlotB", 100);
            var recorder = slotA.AddComponent<DragRecorder>();

            var snap = RunToTerminal("drag UisTestCanvas/MsSlotA -> UisTestCanvas/MsSlotB over 500ms");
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
            var first = RunToTerminal("click? UisTestCanvas/Nope");
            Assert.AreEqual("completed", first.status);
            Assert.AreEqual(1, first.failures.Count, "第一轮:降级行记录在案");

            var second = RunToTerminal("click? UisTestCanvas/Nope");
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
            var savedHook = UnityUse.InputScript.UisEditorHooks.RunEditorAction;
            UnityUse.InputScript.UisEditorHooks.RunEditorAction = null;
            try
            {
                var snap = RunToTerminal("stop_play");
                Assert.AreEqual("failed", snap.status);
                StringAssert.Contains("editor-only", snap.error!.message);
            }
            finally { UnityUse.InputScript.UisEditorHooks.RunEditorAction = savedHook; }
        }

        [Test]
        public void EditorActionVerbs_WithHook_ResultFlowsThroughSeverity()
        {
            var savedHook = UnityUse.InputScript.UisEditorHooks.RunEditorAction;
            var seen = new System.Collections.Generic.List<string>();
            UnityUse.InputScript.UisEditorHooks.RunEditorAction = (verb, args) =>
            {
                seen.Add(verb);
                return UnityUse.InputScript.UisResult.Ok();
            };
            try
            {
                var snap = RunToTerminal("pause_editor true\nprofiler_stop");
                Assert.AreEqual("completed", snap.status);
                CollectionAssert.AreEqual(new[] { "pause_editor", "profiler_stop" }, seen);
            }
            finally { UnityUse.InputScript.UisEditorHooks.RunEditorAction = savedHook; }

            // 失败传播:`?` 降级记录
            UnityUse.InputScript.UisEditorHooks.RunEditorAction = (verb, args) =>
                UnityUse.InputScript.UisResult.Fail("boom");
            try
            {
                var snap2 = RunToTerminal("stop_play?");
                Assert.AreEqual("completed", snap2.status);
                Assert.AreEqual(1, snap2.failures.Count);
                StringAssert.Contains("boom", snap2.failures[0]);
            }
            finally { UnityUse.InputScript.UisEditorHooks.RunEditorAction = savedHook; }
        }

        // ── wait-until-true(2026-10 批次):fake env 三态 + 真实表达式 ──

        private sealed class FakeCondEnv : IUisEnvironment
        {
            public int Calls;
            public int TrueAfter = int.MaxValue;      // 第 N 次调用起为真
            public string? FailWith;                   // 非空 = 求值失败
            private double _fakeSec;                   // 假时钟:每次读取 +10ms(手动 Tick 不走墙钟)
            public double NowSeconds() => _fakeSec += 0.01;
            public bool IsTargetActive(string path) => false;
            public bool LogContains(string filter, double sinceSeconds) => false;
            public void Dispose() { }
            public bool EvalCondition(string expr, out string? error)
            {
                Calls++;
                error = FailWith;
                return error == null && Calls >= TrueAfter;
            }
        }

        private UisRunSnapshot RunWithEnv(string source, IUisEnvironment env)
        {
            var (timeline, errors) = UisDriver.Parse(source);
            Assert.IsEmpty(errors, string.Join("; ", errors.ConvertAll(e => e.Message)));
            var ok = InputScriptScheduler.Instance.TrySubmit(timeline!, new UisBackendDispatch(),
                env, new UisRunOptions { TimeoutSec = 30 }, null, out var reject);
            Assert.IsTrue(ok, reject);
            var ticks = 0;
            while (InputScriptScheduler.Instance.IsRunning && ticks++ < 2000)
                InputScriptScheduler.Instance.Tick();
            Assert.IsFalse(InputScriptScheduler.Instance.IsRunning, "超出 Tick 上限");
            return InputScriptScheduler.Instance.Snapshot;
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
            var snap = RunWithEnv("wait-until-true \"false forever\" timeout 1s", env);
            Assert.AreEqual("failed", snap.status);
            Assert.AreEqual("wait_failed", snap.finished_reason);
            StringAssert.Contains("never became true", snap.error!.message);
        }

        [Test]
        public void WaitUntilTrue_Tolerant_DowngradesTimeout()
        {
            var env = new FakeCondEnv();
            var snap = RunWithEnv("wait-until-true? \"nope\" timeout 1s", env);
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
            // 编辑态(等价 player 兜底路径:钩子 null 走 ScreenCapture)不炸即过——
            // 真实落盘由活体冒烟覆盖
            var snap = RunToTerminal("screenshot?");
            Assert.AreEqual("completed", snap.status);
        }
    }
}
#endif
