#if UNITY_EDITOR && UNITYUSE_INPUTSYSTEM
using NUnit.Framework;
using UnityUse.InputScript;
using UnityUse.InputScript.Injection;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// 自举回环测试：注入后端扮演"用户"驱动虚拟设备，捕获组件采样，归纳器产出脚本——
    /// 录制与回放两半闭环互证（replay(record(replay(S))) ≈ S 的设备级版本）。
    /// 编辑态无射线 → 目标回退坐标（路径形态的归纳由 UisRecorderCompilerTests 覆盖）。
    /// </summary>
    [TestFixture]
    public class UisRecorderRoundtripTests
    {
        private GameObject _captureGo = null!;
        private UisRecorderCapture _capture = null!;

        [SetUp]
        public void SetUp()
        {
            _captureGo = new GameObject("RoundtripCapture");
            _capture = _captureGo.AddComponent<UisRecorderCapture>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_captureGo);
        }

        /// <summary>采样并喂给编译器（TimeMs 用测试时钟，与设备状态同步推进）。</summary>
        private static void Pump(UisRecorderCompiler c, UisRecorderCapture capture, ref int frame, ref double ms)
        {
            var s = capture.BuildSample(frame++);
            Assert.IsNotNull(s, "虚拟设备应在采样时可见");
            s!.TimeMs = ms;
            ms += 16.7;
            c.Feed(s);
        }

        [Test]
        public void InjectedClick_RecordsAsCoordinateClick()
        {
            var backend = new UisBackendInjected();
            var compiler = new UisRecorderCompiler(new UisGeneralizationSettings(), new UisRecorderContext());
            int frame = 0; double ms = 0;

            try
            {
                Pump(compiler, _capture, ref frame, ref ms);
                backend.MoveTo(new UisTarget { HasCoord = true, X = 960, Y = 540 });
                Pump(compiler, _capture, ref frame, ref ms);
                backend.PointerDown(new UisTarget { HasCoord = true, X = 960, Y = 540 }, 0);
                Pump(compiler, _capture, ref frame, ref ms);
                backend.PointerUp(new UisTarget { HasCoord = true, X = 960, Y = 540 }, 0);
                Pump(compiler, _capture, ref frame, ref ms);

                CollectionAssert.AreEqual(new[] { "click 960,540" }, compiler.Actions,
                    "注入的指针点击应被录制为坐标 click（编辑态无射线）");
            }
            finally
            {
                backend.ReleaseAllHeld();
            }
        }

        [Test]
        public void InjectedTapHold_RecordsTapOrHold()
        {
            var backend = new UisBackendInjected();
            var compiler = new UisRecorderCompiler(new UisGeneralizationSettings(), new UisRecorderContext());
            int frame = 0; double ms = 0;

            try
            {
                Pump(compiler, _capture, ref frame, ref ms);
                backend.KeyDown("Space");
                Pump(compiler, _capture, ref frame, ref ms);
                backend.KeyUp("Space");
                Pump(compiler, _capture, ref frame, ref ms);

                Assert.AreEqual(1, compiler.Actions.Count);
                StringAssert.StartsWith("tap Space", compiler.Actions[0]);

                // hold：按住跨多帧（gap ≥ 阈值会合法地插入 wait 行）
                backend.KeyDown("W");
                for (var i = 0; i < 25; i++) Pump(compiler, _capture, ref frame, ref ms);
                backend.KeyUp("W");
                Pump(compiler, _capture, ref frame, ref ms);
                Assert.IsTrue(compiler.Actions.Count is 2 or 3,
                    $"tap+hold(±wait)，实际: {string.Join(", ", compiler.Actions)}");
                StringAssert.StartsWith("hold W", compiler.Actions[compiler.Actions.Count - 1]);
            }
            finally
            {
                backend.ReleaseAllHeld();
            }
        }
    }
}
#endif
