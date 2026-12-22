#if UNITY_EDITOR
using NUnit.Framework;
using UnityUse.Usl;

namespace UnityUse.Test.Editor
{
    /// <summary>
    /// UslDriver 解析测试：语法形态 → AST 断言；错误策略（全量收集 + 最近动词建议 + 单位校验）。
    /// </summary>
    [TestFixture]
    public class UslDriverTests
    {
        private static UslTimeline ParseOk(string source)
        {
            var (timeline, errors) = UslDriver.Parse(source);
            Assert.IsEmpty(errors, "不应有解析错误: " +
                string.Join("; ", errors.ConvertAll(e => $"L{e.Line} {e.Message}")));
            return timeline!;
        }

        private static UslActionStmt Single(string source)
        {
            var tl = ParseOk(source);
            Assert.AreEqual(1, tl.Statements.Count, "应恰一条顶层语句");
            return (UslActionStmt)tl.Statements[0];
        }

        // ── 形态 ──

        [Test]
        public void Click_Path_SeverityArgs()
        {
            var act = Single("click Canvas/Panel/OKBtn");
            Assert.AreEqual("click", act.Verb);
            Assert.AreEqual(UslSeverity.None, act.Severity);
            var path = (UslPathArg)act.Args[0];
            Assert.AreEqual("Canvas/Panel/OKBtn", path.Path);
            Assert.IsFalse(path.AtSign);
        }

        [Test]
        public void Click_AtPathOffset_Button_Modifier()
        {
            var act = Single("click! right @Canvas/HUD/StartBtn +0,-40");
            Assert.AreEqual("click", act.Verb);
            Assert.AreEqual(UslSeverity.Strict, act.Severity);
            Assert.AreEqual(2, act.Args.Count, "button IDENT + @path");
            var path = (UslPathArg)act.Args[1];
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
            var coord = (UslCoordArg)act.Args[0];
            Assert.AreEqual(960, coord.X, 0.001f);
            Assert.AreEqual(540, coord.Y, 0.001f);
        }

        [Test]
        public void Click_SingleSegment_IdentPath()
        {
            var act = Single("click OKBtn");
            // 单段路径 = IDENT 参数（驱动层按动词语境解释），语法层保持 IDENT
            Assert.IsInstanceOf<UslIdentArg>(act.Args[0]);
        }

        [Test]
        public void Duration_Units()
        {
            var hold = Single("hold W 30f");
            var dur = (UslNumberArg)hold.Args[1];
            Assert.AreEqual(30, dur.Value, 0.001f);
            Assert.AreEqual("f", dur.Unit);

            var wait = Single("wait 500ms");
            Assert.AreEqual("ms", ((UslNumberArg)wait.Args[0]).Unit);

            var wait2 = Single("wait 2s");
            Assert.AreEqual("s", ((UslNumberArg)wait2.Args[0]).Unit);
        }

        [Test]
        public void Drag_Form()
        {
            var act = Single("drag @Canvas/Bag/SlotA -> @Canvas/Bag/SlotB over 12f");
            Assert.AreEqual("drag", act.Verb);
            Assert.AreEqual(5, act.Args.Count, "from + arrow + to + 'over' + duration");
            Assert.IsInstanceOf<UslArrowArg>(act.Args[1]);
            Assert.AreEqual("over", ((UslIdentArg)act.Args[3]).Name);
        }

        [Test]
        public void Repeat_Block_And_Inline()
        {
            var tl = ParseOk("repeat 3 {\n    click A/B\n    wait 2f\n}");
            var rep = (UslRepeatStmt)tl.Statements[0];
            Assert.AreEqual(3, rep.Count);
            Assert.AreEqual(2, rep.Body.Count);
            Assert.AreEqual("click", ((UslActionStmt)rep.Body[0]).Verb);

            var tl2 = ParseOk("repeat 5 click A/B");
            var rep2 = (UslRepeatStmt)tl2.Statements[0];
            Assert.AreEqual(1, rep2.Body.Count, "单语句体");
        }

        [Test]
        public void Type_StringUnescape()
        {
            var act = Single("type @Canvas/Login/UserField \"agent\\\"@test.dev\"");
            var s = (UslStringArg)act.Args[1];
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
            var act = Single("wait-until-active scene:UslPlayground/MainPanel/LatePanel timeout 5s");
            var path = (UslPathArg)act.Args[0];
            Assert.AreEqual("scene:UslPlayground/MainPanel/LatePanel", path.Path);
        }

        [Test]
        public void SceneQualified_AtPath_Form_Parses()
        {
            var act = Single("click @scene:DontDestroyOnLoad/HUD/Panel");
            var path = (UslPathArg)act.Args[0];
            Assert.AreEqual("scene:DontDestroyOnLoad/HUD/Panel", path.Path);
            Assert.IsTrue(path.AtSign);
        }

        [Test]
        public void Scroll_Form_Parses()
        {
            var act = Single("scroll @Canvas/ListView +3");
            Assert.AreEqual("scroll", act.Verb);
            Assert.AreEqual(2, act.Args.Count);
            Assert.AreEqual(3, ((UslNumberArg)act.Args[1]).Value, 0.001f);
            Assert.IsNull(((UslNumberArg)act.Args[1]).Unit);

            var act2 = Single("scroll -2");
            Assert.AreEqual(-2, ((UslNumberArg)act2.Args[0]).Value, 0.001f, "负刻度折入 Value");

            var (_, errs) = UslDriver.Parse("scroll +0");
            Assert.IsNotEmpty(errs, "0 刻度应被拒");
            var (_, errs2) = UslDriver.Parse("scroll left +3");
            Assert.IsNotEmpty(errs, "多余 IDENT 应被拒");
        }

        [Test]
        public void QuotedPath_Parses()
        {
            // 名字含空格（Scroll View 等）：目标位 STRING 在 AST 保持 UslStringArg，
            // 引号→路径的转换发生在调度器 ToTarget（执行期寻址）
            var act = Single("click \"UslPlayground/MainPanel/Scroll View/Viewport/Content/SlotA\"");
            var path = (UslStringArg)act.Args[0];
            Assert.AreEqual("UslPlayground/MainPanel/Scroll View/Viewport/Content/SlotA", path.Value);

            var act2 = Single("drag \"Scroll View/Content/SlotA\" -> \"Scroll View/Content/SlotD\" over 12f");
            Assert.AreEqual("Scroll View/Content/SlotA", ((UslStringArg)act2.Args[0]).Value);

            var act3 = Single("wait-until-active \"My Panel/Late\" timeout 5s");
            Assert.AreEqual("My Panel/Late", ((UslStringArg)act3.Args[0]).Value);

            // type 位置消歧：双 STRING = 引号目标 + 文本；单 STRING = 文本
            var act4 = Single("type \"Scroll View/Content/TmpField\" \"hello world\"");
            Assert.AreEqual(2, act4.Args.Count);
            var act5 = Single("type \"plain text\"");
            Assert.AreEqual(1, act5.Args.Count);
        }

        [Test]
        public void LeadingSlashPath_Parses()
        {
            // get_object 的 path 字段带前导斜杠——复制即用（多段与单段均应可解析）
            var act = Single("click /Canvas/Panel/OKBtn");
            Assert.AreEqual("/Canvas/Panel/OKBtn", ((UslPathArg)act.Args[0]).Path);

            var act2 = Single("click /UslPlayground");
            Assert.AreEqual("/UslPlayground", ((UslPathArg)act2.Args[0]).Path);
        }

        [Test]
        public void Comments_BlankLines_TotalLines()
        {
            // NU-140 口径统一：total_lines = 物理行（与 stmt.Line / 错误 line 同源），
            // 注释与空行计入——current_line 永不超过 total_lines，进度读数不再矛盾
            var tl = ParseOk("// header\n\nmove 100,100\n// inline note\nclick A/B\n\n");
            Assert.AreEqual(6, tl.TotalLines, "物理行数（末尾换行不算新行）");
            Assert.AreEqual(2, tl.Statements.Count);
            foreach (var s in tl.Statements)
                Assert.LessOrEqual(s.Line, tl.TotalLines, "语句物理行号必须落在 total_lines 内");
        }

        // ── 错误：全量收集 + 建议 ──

        [Test]
        public void Errors_AllReportedAtOnce()
        {
            var (timeline, errors) = UslDriver.Parse("press A\nclick B/C\nwait 5\n");
            Assert.IsNull(timeline);
            Assert.AreEqual(2, errors.Count, "unknown verb + missing unit 一次性全报");
        }

        [Test]
        public void Error_UnknownVerb_SuggestsClosest()
        {
            var (_, errors) = UslDriver.Parse("clik Space");
            Assert.AreEqual(1, errors.Count);
            StringAssert.Contains("click", errors[0].Hint ?? "", "编辑距离 ≤ 2 应建议最接近动词");
        }

        [Test]
        public void Error_WaitMissingUnit()
        {
            var (_, errors) = UslDriver.Parse("wait 5");
            Assert.AreEqual(1, errors.Count);
            StringAssert.Contains("unit", errors[0].Message);
        }

        [Test]
        public void Error_UnknownUnit()
        {
            var (_, errors) = UslDriver.Parse("wait 5x");
            Assert.AreEqual(1, errors.Count);
            StringAssert.Contains("unknown time unit", errors[0].Message);
        }

        [Test]
        public void Error_SyntaxError_HasLine()
        {
            var (_, errors) = UslDriver.Parse("click A/B\nthis is ((( garbage\n");
            Assert.IsNotEmpty(errors);
            Assert.GreaterOrEqual(errors[0].Line, 2, "语法错误应带行号");
        }

        [Test]
        public void Error_KeyBadMode()
        {
            var (_, errors) = UslDriver.Parse("key sideways W");
            Assert.IsNotEmpty(errors);
            StringAssert.Contains("down", errors[0].Message);
        }

        // ── 动作动词(2026-10 批次):形态 + `!` 拒绝 ──

        [Test]
        public void ActionVerbs_ValidForms_Parse()
        {
            ParseOk("log \"checkpoint reached\"");
            ParseOk("log \"careful\" warning");
            ParseOk("pause_editor");
            ParseOk("pause_editor false");
            ParseOk("stop_play");
            ParseOk("screenshot");
            ParseOk("screenshot \"Temp/shot1.png\"");
            ParseOk("profiler_record");
            ParseOk("profiler_record \"Temp/prof.data\"");
            ParseOk("profiler_stop");
        }

        [Test]
        public void ActionVerbs_Bang_Rejected()
        {
            // 动作动词无射线/目标语义,'!' 无意义——校验层拒绝(语法层不感知动词身份)
            foreach (var src in new[] { "log! \"x\"", "pause_editor!", "stop_play!",
                                        "screenshot! \"a.png\"", "profiler_record!", "profiler_stop!" })
            {
                var (_, errors) = UslDriver.Parse(src);
                Assert.IsNotEmpty(errors, src + " 应被拒绝");
                StringAssert.Contains("'!' is meaningless", errors[0].Message, src);
            }
        }

        // ── wait-until-true(2026-10 批次)──

        [Test]
        public void WaitUntilTrue_ValidForm_Parses()
        {
            var act = Single("wait-until-true \"Time.frameCount >= 100\" timeout 5s");
            Assert.AreEqual("wait-until-true", act.Verb);
            var (_, errors) = UslDriver.Parse("wait-until-true \"x > 1\"");
            Assert.IsEmpty(errors);
        }

        [Test]
        public void WaitUntilTrue_BareWord_Rejected()
        {
            var (_, errors) = UslDriver.Parse("wait-until-true frameCount");
            Assert.IsNotEmpty(errors, "裸词必须拒绝(表达式含 > < ( ),UIS 词法没有)");
            StringAssert.Contains("quoted", errors[0].Message);
        }

        [Test]
        public void WaitUntilTrue_Bang_Rejected()
        {
            var (_, errors) = UslDriver.Parse("wait-until-true! \"x > 1\"");
            Assert.IsNotEmpty(errors);
            StringAssert.Contains("'!'", errors[0].Message);
        }

        [Test]
        public void ActionVerbs_BadShapes_Reported()
        {
            var (_, e1) = UslDriver.Parse("log");                 // 缺消息
            Assert.IsNotEmpty(e1);
            StringAssert.Contains("form", e1[0].Message);

            var (_, e2) = UslDriver.Parse("log \"x\" verbose");  // 级别非法
            Assert.IsNotEmpty(e2);
            StringAssert.Contains("level", e2[0].Message);

            var (_, e3) = UslDriver.Parse("pause_editor maybe");   // 非 true/false
            Assert.IsNotEmpty(e3);

            var (_, e4) = UslDriver.Parse("screenshot shot.png");   // 裸路径(含点非 IDENT)——语法层就炸
            Assert.IsNotEmpty(e4);

            var (_, e5) = UslDriver.Parse("stop_play now");        // 多余参数
            Assert.IsNotEmpty(e5);
        }
    }
}
#endif
