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
            _canvasGo = new GameObject("UisTestCanvas", typeof(Canvas));
            _canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _esGo = new GameObject("UisTestES", typeof(EventSystem), typeof(StandaloneInputModule));

            _buttonGo = new GameObject("UisTestButton", typeof(RectTransform), typeof(Image), typeof(Button));
            _buttonGo.transform.SetParent(_canvasGo.transform, false);
            var rt = (RectTransform)_buttonGo.transform;
            rt.sizeDelta = new Vector2(200, 100);
            rt.anchoredPosition = Vector2.zero;
            _button = _buttonGo.GetComponent<Button>();

            _canvasGo.hideFlags = HideFlags.HideAndDontSave;
            _esGo.hideFlags = HideFlags.HideAndDontSave;
            _buttonGo.hideFlags = HideFlags.HideAndDontSave;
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
            Assert.AreEqual(0, _clickCount, "第 1 帧只应有 down（物理真实：down/up 分帧）");
            Assert.IsTrue(InputScriptScheduler.Instance.IsRunning);

            InputScriptScheduler.Instance.Tick();
            Assert.AreEqual(1, _clickCount, "第 2 帧 up+click");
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
            go.hideFlags = HideFlags.HideAndDontSave;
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
    }
}
#endif
