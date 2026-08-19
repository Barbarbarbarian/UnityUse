using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
    /// <summary>
    /// 条件位置完整 truthiness（2026-08，CSharpCompatibility.md §5 扩展）：
    /// bool/null/Unity 假 null（原有）+ string 非空/数值非 0/集合有元素/对象非 null（新增）。
    /// 覆盖 if/while/三元/&&/! 各条件入口（统一走 RequireBool→Truthiness）。
    /// </summary>
    [TestFixture]
    public class TruthinessTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        #region 原有语义（回归锁定）

        [Test]
        public void Truthy_Bool_AndNull()
        {
            Assert.That(_testHelper.ExecuteScript("if (true) { 1; } else { 2; }"), Is.EqualTo(1));
            Assert.That(_testHelper.ExecuteScript("var x = default(string); if (x) { 1; } else { 2; }"), Is.EqualTo(2));
        }

        [Test]
        public void Truthy_UnityFakeNull_IsFalse()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"zz\"); UnityEngine.Object.DestroyImmediate(go); " +
                "if (go) { 1; } else { 2; }");
            Assert.That(result, Is.EqualTo(2), "已销毁的 Unity 对象（假 null）应为 false");
        }

        #endregion

        #region 新增 truthiness

        [Test]
        public void Truthy_String_NonEmptyVsEmpty()
        {
            Assert.That(_testHelper.ExecuteScript("var s = \"x\"; if (s) { 1; } else { 2; }"), Is.EqualTo(1));
            Assert.That(_testHelper.ExecuteScript("var s = \"\"; if (s) { 1; } else { 2; }"), Is.EqualTo(2));
        }

        [Test]
        public void Truthy_Number_NonZeroVsZero()
        {
            Assert.That(_testHelper.ExecuteScript("var n = 1; if (n) { 1; } else { 2; }"), Is.EqualTo(1));
            Assert.That(_testHelper.ExecuteScript("var n = 0; if (n) { 1; } else { 2; }"), Is.EqualTo(2));
            Assert.That(_testHelper.ExecuteScript("var f = 0.0; if (f) { 1; } else { 2; }"), Is.EqualTo(2), "0.0 浮点应为 false");
        }

        [Test]
        public void Truthy_Collection_HasElementsVsEmpty()
        {
            Assert.That(_testHelper.ExecuteScript(
                "var l = new List<int>(); l.Add(1); if (l) { 1; } else { 2; }"), Is.EqualTo(1));
            Assert.That(_testHelper.ExecuteScript(
                "var l = new List<int>(); if (l) { 1; } else { 2; }"), Is.EqualTo(2), "空 List 应为 false");
            Assert.That(_testHelper.ExecuteScript(
                "var arr = new int[0]; if (arr) { 1; } else { 2; }"), Is.EqualTo(2), "空数组应为 false");
            Assert.That(_testHelper.ExecuteScript(
                "var d = new Dictionary<string, int>(); if (d) { 1; } else { 2; }"), Is.EqualTo(2), "空 Dictionary 应为 false");
        }

        [Test]
        public void Truthy_PlainObject_NonNullIsTrue()
        {
            Assert.That(_testHelper.ExecuteScript(
                "var o = new System.Text.StringBuilder(); if (o) { 1; } else { 2; }"), Is.EqualTo(1),
                "普通非 null 对象应为 true");
        }

        #endregion

        #region 条件入口覆盖（if 之外的统一漏斗）

        [Test]
        public void Truthy_WhileAndTernaryAndLogicalNot()
        {
            // while：空字符串立即退出
            Assert.That(_testHelper.ExecuteScript(
                "var s = \"\"; var c = 0; while (s) { c = c + 1; break; } c;"), Is.EqualTo(0));
            // 三元
            Assert.That(_testHelper.ExecuteScript("var n = 5; var r = n ? \"big\" : \"zero\"; r;"), Is.EqualTo("big"));
            // && 与 !
            Assert.That(_testHelper.ExecuteScript("var s = \"x\"; if (s && !default(string)) { 1; } else { 2; }"), Is.EqualTo(1));
        }

        #endregion
    }
}
