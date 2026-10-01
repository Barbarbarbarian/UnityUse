#if UNITY_EDITOR
using System.Linq;
using NUnit.Framework;
using UnityUse.InputScript;
using UnityEngine;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UisRecorderCompiler 流式归纳测试（纯逻辑，合成采样序列——无捕获/无 Input System）。
    /// 采样 TimeMs 为净时钟语义：暂停窗口已在时间轴上扣除（间隔自然拼接，不产生 wait）。
    /// </summary>
    [TestFixture]
    public class UisRecorderCompilerTests
    {
        private static UisGeneralizationSettings S() => new();   // 默认值即被测契约

#nullable enable
        private static UisSample Sample(int frame, double ms, bool lmb = false, string[]? keys = null,
            string? focus = null, string? hover = null, float scroll = 0f, Vector2? pos = null)
            => new()
            {
                Frame = frame,
                TimeMs = ms,
                Lmb = lmb,
                PressedKeys = keys ?? System.Array.Empty<string>(),
                FocusedField = focus,
                HoverPath = hover,
                ScrollY = scroll,
                MousePos = pos ?? new Vector2(500, 300),
            };
#nullable restore

        private static UisRecorderCompiler Feed(params UisSample[] samples)
        {
            var c = new UisRecorderCompiler(S(), new UisRecorderContext());
            foreach (var s in samples) c.Feed(s);
            return c;
        }

        [Test]
        public void Click_SmallDrift_TargetFromDownHover()
        {
            var c = Feed(
                Sample(0, 0),
                Sample(1, 16, lmb: true, hover: "Canvas/Panel/OKBtn"),
                Sample(2, 33, hover: "Canvas/Panel/OKBtn"));
            Assert.AreEqual("click Canvas/Panel/OKBtn", c.Actions.Single());
        }

        // ── NeedsQuotes 对齐 UIS 词法 IDENT（2026-10 修复:Unicode IsLetterOrDigit 曾放过中文名） ──

        [Test]
        public void NeedsQuotes_MatchesAsciiIdentLexing()
        {
            Assert.IsFalse(UisPathFormat.NeedsQuotes("Btn_1"), "常规 IDENT 无需引号");
            Assert.IsFalse(UisPathFormat.NeedsQuotes("scene:DontDestroyOnLoad/Root"), "scene: 限定属 IDENT 中段字符集");
            Assert.IsTrue(UisPathFormat.NeedsQuotes("我的按钮"), "Unicode 字母不属 UIS IDENT（ASCII-only）——不引号则回放必炸");
            Assert.IsTrue(UisPathFormat.NeedsQuotes("按钮/我的面板"), "任一段含中文都需引号");
            Assert.IsTrue(UisPathFormat.NeedsQuotes("2Fast"), "首字符数字超出 IDENT");
            Assert.IsTrue(UisPathFormat.NeedsQuotes("-Lead"), "首字符 '-' 不属 IDENT 首字符集");
            Assert.IsTrue(UisPathFormat.NeedsQuotes("Has Space"), "空格需引号");
        }

        [Test]
        public void Click_NoHover_FallsBackToCoordinates()
        {
            var c = Feed(
                Sample(0, 0),
                Sample(1, 16, lmb: true),
                Sample(2, 33));
            Assert.AreEqual("click 500,300", c.Actions.Single());
        }

        [Test]
        public void Drag_LargeDisplacement_OverFrames()
        {
            var c = Feed(
                Sample(0, 0),
                Sample(1, 16, lmb: true, hover: "Canvas/Bag/SlotA", pos: new Vector2(100, 100)),
                Sample(5, 80, lmb: true, hover: "Canvas/Bag/SlotB", pos: new Vector2(300, 100)),
                Sample(6, 97, hover: "Canvas/Bag/SlotB", pos: new Vector2(300, 100)));
            Assert.AreEqual("drag Canvas/Bag/SlotA -> Canvas/Bag/SlotB over 5f", c.Actions.Single());
        }

        [Test]
        public void Tap_Or_Hold_ByThreshold()
        {
            var fast = Feed(
                Sample(0, 0),
                Sample(1, 16, keys: new[] { "Space" }),
                Sample(2, 40));
            Assert.AreEqual("tap Space", fast.Actions.Single());

            var slow = Feed(
                Sample(0, 0),
                Sample(1, 16, keys: new[] { "W" } ),
                Sample(19, 320),
                Sample(20, 336));
            Assert.IsTrue(slow.Actions.Count == 1 && slow.Actions[0].StartsWith("hold W "),
                $"应为单条 hold，实际: {string.Join(", ", slow.Actions)}");
        }

        [Test]
        public void Chord_CtrlClick_EmitsKeyDownAroundAction()
        {
            var c = Feed(
                Sample(0, 0),
                Sample(1, 16, keys: new[] { "LeftCtrl" }),
                Sample(2, 40, lmb: true, keys: new[] { "LeftCtrl" }, hover: "Canvas/Item"),
                Sample(3, 60, keys: new[] { "LeftCtrl" }, hover: "Canvas/Item"),
                Sample(4, 80));
            CollectionAssert.AreEqual(new[]
            {
                "key down LeftControl",
                "click Canvas/Item",
                "key up LeftControl",
            }, c.Actions);
        }

        [Test]
        public void Type_AccumulatesWithShiftAndBackspace()
        {
            var c = Feed(
                Sample(0, 0),
                Sample(1, 16, focus: "Canvas/Dialog/Field", keys: new[] { "H" }),
                Sample(2, 33, focus: "Canvas/Dialog/Field"),
                Sample(3, 50, focus: "Canvas/Dialog/Field", keys: new[] { "LeftShift", "I" }),
                Sample(4, 66, focus: "Canvas/Dialog/Field", keys: new[] { "LeftShift" }),
                Sample(5, 83, focus: "Canvas/Dialog/Field"),
                Sample(6, 100, focus: "Canvas/Dialog/Field", keys: new[] { "Backspace" }),
                Sample(7, 116));
            // h → +I(shift) → Backspace 删尾 → "h"
            Assert.AreEqual("type Canvas/Dialog/Field \"h\"", c.Actions.Single());
        }

        [Test]
        public void Type_EnterSubmits_TapEnterAfterFlush()
        {
            var c = Feed(
                Sample(0, 0),
                Sample(1, 16, focus: "Canvas/Field", keys: new[] { "A" }),
                Sample(2, 33, focus: "Canvas/Field"),
                Sample(3, 50, focus: "Canvas/Field", keys: new[] { "Enter" }),
                Sample(4, 66));
            CollectionAssert.AreEqual(new[] { "type Canvas/Field \"a\"", "tap Enter" }, c.Actions);
        }

        [Test]
        public void Scroll_MergesConsecutiveFrames()
        {
            var c = Feed(
                Sample(0, 0),
                Sample(1, 16, hover: "Canvas/Scroll View", scroll: -120f),
                Sample(2, 33, hover: "Canvas/Scroll View", scroll: -120f),
                Sample(3, 50, hover: "Canvas/Scroll View", scroll: -120f),
                Sample(4, 66));
            Assert.AreEqual("scroll \"Canvas/Scroll View\" -3", c.Actions.Single());
        }

        [Test]
        public void Wait_InsertedOnlyAboveThreshold()
        {
            var c = new UisRecorderCompiler(S(), new UisRecorderContext());
            c.Feed(Sample(0, 0));
            c.Feed(Sample(1, 16, lmb: true, hover: "A/B"));
            c.Feed(Sample(2, 33, hover: "A/B"));          // click @33ms
            c.Feed(Sample(3, 200, lmb: true, hover: "C/D"));   // 间隙 167ms < 200 → 无 wait
            c.Feed(Sample(4, 217, hover: "C/D"));
            CollectionAssert.AreEqual(new[] { "click A/B", "click C/D" }, c.Actions);

            var c2 = new UisRecorderCompiler(S(), new UisRecorderContext());
            c2.Feed(Sample(0, 0));
            c2.Feed(Sample(1, 16, lmb: true, hover: "A/B"));
            c2.Feed(Sample(2, 33, hover: "A/B"));
            c2.Feed(Sample(3, 400, lmb: true, hover: "C/D"));   // 间隙（至 up 时刻 417-33=384ms）≥ 200 → wait
            c2.Feed(Sample(4, 417, hover: "C/D"));
            CollectionAssert.AreEqual(new[] { "click A/B", "wait 384ms", "click C/D" }, c2.Actions);
        }

        [Test]
        public void PauseSplice_NoWaitAcrossGap()
        {
            // 净时钟：暂停窗口扣除后 T1→T2 无跳变——间隔 < 阈值，不产生 wait
            var c = new UisRecorderCompiler(S(), new UisRecorderContext());
            c.Feed(Sample(0, 0));
            c.Feed(Sample(1, 16, lmb: true, hover: "A/B"));
            c.Feed(Sample(2, 33, hover: "A/B"));
            // ── 暂停 30 秒（真实时间），净时钟不走了 ──
            c.Feed(Sample(3, 49, lmb: true, hover: "C/D"));
            c.Feed(Sample(4, 65, hover: "C/D"));
            CollectionAssert.AreEqual(new[] { "click A/B", "click C/D" }, c.Actions);
        }

        [Test]
        public void Finalize_HeaderAndTrailingNote()
        {
            var c = Feed(
                Sample(0, 0),
                Sample(1, 16, lmb: true, hover: "A/B"),
                Sample(2, 33, hover: "A/B"));
            var text = c.Finalize("stopped by play mode exit");
            StringAssert.StartsWith("// ── recorded", text);
            StringAssert.Contains("frames: 3", text);
            StringAssert.Contains("click A/B", text);
            StringAssert.EndsWith("stopped by play mode exit" + "\n", text.TrimEnd() + "\n");
        }

        [Test]
        public void Move_WhenEnabled_AfterSettle()
        {
            var s = S();
            s.RecordMouseMoves = true;
            var c = new UisRecorderCompiler(s, new UisRecorderContext());
            c.Feed(Sample(0, 0));
            c.Feed(Sample(1, 16, hover: "Canvas/HUD"));
            c.Feed(Sample(2, 450, hover: "Canvas/HUD"));
            Assert.AreEqual("move Canvas/HUD", c.Actions.Single());
        }
    }
}
#endif
