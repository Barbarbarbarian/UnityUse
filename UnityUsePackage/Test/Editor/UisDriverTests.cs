#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.InputScript;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UisDriver 解析测试：语法形态 → AST 断言；错误策略（全量收集 + 最近动词建议 + 单位校验）。
    /// </summary>
    [TestFixture]
    public class UisDriverTests
    {
        private static UisTimeline ParseOk(string source)
        {
            var (timeline, errors) = UisDriver.Parse(source);
            Assert.IsEmpty(errors, "不应有解析错误: " +
                string.Join("; ", errors.ConvertAll(e => $"L{e.Line} {e.Message}")));
            return timeline!;
        }

        private static UisActionStmt Single(string source)
        {
            var tl = ParseOk(source);
            Assert.AreEqual(1, tl.Statements.Count, "应恰一条顶层语句");
            return (UisActionStmt)tl.Statements[0];
        }

        // ── 形态 ──

        [Test]
        public void Click_Path_SeverityArgs()
        {
            var act = Single("click Canvas/Panel/OKBtn");
            Assert.AreEqual("click", act.Verb);
            Assert.AreEqual(UisSeverity.None, act.Severity);
            var path = (UisPathArg)act.Args[0];
            Assert.AreEqual("Canvas/Panel/OKBtn", path.Path);
            Assert.IsFalse(path.AtSign);
        }

        [Test]
        public void Click_AtPathOffset_Button_Modifier()
        {
            var act = Single("click! right @Canvas/HUD/StartBtn +0,-40");
            Assert.AreEqual("click", act.Verb);
            Assert.AreEqual(UisSeverity.Strict, act.Severity);
            Assert.AreEqual(2, act.Args.Count, "button IDENT + @path");
            var path = (UisPathArg)act.Args[1];
            Assert.AreEqual("Canvas/HUD/StartBtn", path.Path);
            Assert.IsTrue(path.AtSign);
            Assert.IsNotNull(path.Offset);
            Assert.AreEqual(0, path.Offset!.X, 0.001f);
            Assert.AreEqual(-40, path.Offset.Y, 0.001f);
        }

        [Test]
        public void Click_Coordinate()
        {
            var act = Single("click 960,540");
            var coord = (UisCoordArg)act.Args[0];
            Assert.AreEqual(960, coord.X, 0.001f);
            Assert.AreEqual(540, coord.Y, 0.001f);
        }

        [Test]
        public void Click_SingleSegment_IdentPath()
        {
            var act = Single("click OKBtn");
            // 单段路径 = IDENT 参数（驱动层按动词语境解释），语法层保持 IDENT
            Assert.IsInstanceOf<UisIdentArg>(act.Args[0]);
        }

        [Test]
        public void Duration_Units()
        {
            var hold = Single("hold W 30f");
            var dur = (UisNumberArg)hold.Args[1];
            Assert.AreEqual(30, dur.Value, 0.001f);
            Assert.AreEqual("f", dur.Unit);

            var wait = Single("wait 500ms");
            Assert.AreEqual("ms", ((UisNumberArg)wait.Args[0]).Unit);

            var wait2 = Single("wait 2s");
            Assert.AreEqual("s", ((UisNumberArg)wait2.Args[0]).Unit);
        }

        [Test]
        public void Drag_Form()
        {
            var act = Single("drag @Canvas/Bag/SlotA -> @Canvas/Bag/SlotB over 12f");
            Assert.AreEqual("drag", act.Verb);
            Assert.AreEqual(5, act.Args.Count, "from + arrow + to + 'over' + duration");
            Assert.IsInstanceOf<UisArrowArg>(act.Args[1]);
            Assert.AreEqual("over", ((UisIdentArg)act.Args[3]).Name);
        }

        [Test]
        public void Repeat_Block_And_Inline()
        {
            var tl = ParseOk("repeat 3 {\n    click A/B\n    wait 2f\n}");
            var rep = (UisRepeatStmt)tl.Statements[0];
            Assert.AreEqual(3, rep.Count);
            Assert.AreEqual(2, rep.Body.Count);
            Assert.AreEqual("click", ((UisActionStmt)rep.Body[0]).Verb);

            var tl2 = ParseOk("repeat 5 click A/B");
            var rep2 = (UisRepeatStmt)tl2.Statements[0];
            Assert.AreEqual(1, rep2.Body.Count, "单语句体");
        }

        [Test]
        public void Type_StringUnescape()
        {
            var act = Single("type @Canvas/Login/UserField \"agent\\\"@test.dev\"");
            var s = (UisStringArg)act.Args[1];
            Assert.AreEqual("agent\"@test.dev", s.Value);
        }

        [Test]
        public void WaitUntil_Timeout()
        {
            var act = Single("wait-until-active Canvas/ResultPanel timeout 5s");
            Assert.AreEqual(3, act.Args.Count, "path + 'timeout' + duration");
        }

        [Test]
        public void SceneQualifiedTarget_Parses()
        {
            // 冒号进 IDENT 字符集（2026-09 寻址统一）：scene:Foo 首段为一个 IDENT，路径规则天然兼容
            var act = Single("wait-until-active scene:UisPlayground/MainPanel/LatePanel timeout 5s");
            var path = (UisPathArg)act.Args[0];
            Assert.AreEqual("scene:UisPlayground/MainPanel/LatePanel", path.Path);
        }

        [Test]
        public void SceneQualified_AtPath_Form_Parses()
        {
            var act = Single("click @scene:DontDestroyOnLoad/HUD/Panel");
            var path = (UisPathArg)act.Args[0];
            Assert.AreEqual("scene:DontDestroyOnLoad/HUD/Panel", path.Path);
            Assert.IsTrue(path.AtSign);
        }

        [Test]
        public void LeadingSlashPath_Parses()
        {
            // get_object 的 path 字段带前导斜杠——复制即用（多段与单段均应可解析）
            var act = Single("click /Canvas/Panel/OKBtn");
            Assert.AreEqual("/Canvas/Panel/OKBtn", ((UisPathArg)act.Args[0]).Path);

            var act2 = Single("click /UisPlayground");
            Assert.AreEqual("/UisPlayground", ((UisPathArg)act2.Args[0]).Path);
        }

        [Test]
        public void Comments_BlankLines_TotalLines()
        {
            var tl = ParseOk("// header\n\nmove 100,100\n// inline note\nclick A/B\n\n");
            Assert.AreEqual(2, tl.TotalLines, "非空非注释行计数");
            Assert.AreEqual(2, tl.Statements.Count);
        }

        // ── 错误：全量收集 + 建议 ──

        [Test]
        public void Errors_AllReportedAtOnce()
        {
            var (timeline, errors) = UisDriver.Parse("press A\nclick B/C\nwait 5\n");
            Assert.IsNull(timeline);
            Assert.AreEqual(2, errors.Count, "unknown verb + missing unit 一次性全报");
        }

        [Test]
        public void Error_UnknownVerb_SuggestsClosest()
        {
            var (_, errors) = UisDriver.Parse("clik Space");
            Assert.AreEqual(1, errors.Count);
            StringAssert.Contains("click", errors[0].Hint ?? "", "编辑距离 ≤ 2 应建议最接近动词");
        }

        [Test]
        public void Error_WaitMissingUnit()
        {
            var (_, errors) = UisDriver.Parse("wait 5");
            Assert.AreEqual(1, errors.Count);
            StringAssert.Contains("unit", errors[0].Message);
        }

        [Test]
        public void Error_UnknownUnit()
        {
            var (_, errors) = UisDriver.Parse("wait 5x");
            Assert.AreEqual(1, errors.Count);
            StringAssert.Contains("unknown time unit", errors[0].Message);
        }

        [Test]
        public void Error_SyntaxError_HasLine()
        {
            var (_, errors) = UisDriver.Parse("click A/B\nthis is ((( garbage\n");
            Assert.IsNotEmpty(errors);
            Assert.GreaterOrEqual(errors[0].Line, 2, "语法错误应带行号");
        }

        [Test]
        public void Error_KeyBadMode()
        {
            var (_, errors) = UisDriver.Parse("key sideways W");
            Assert.IsNotEmpty(errors);
            StringAssert.Contains("down", errors[0].Message);
        }
    }
}
#endif
