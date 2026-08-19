using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
    /// <summary>
    /// 类型保真批次（2026-08）行为测试：数组字面量保留元素类型、params 打包容错、
    /// is/as 数组后缀、数组/泛型变量声明。验收锚点是字符串方法验证暴露的 4 个 FAIL 用例。
    /// </summary>
    [TestFixture]
    public class TypeFidelityTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        #region 数组字面量保类型（new T[]{...} → T[] 而非 object[]）

        [Test]
        public void TypedArray_ElementTypePreserved()
        {
            Assert.That(_testHelper.ExecuteScript(
                "var a = new char[]{','}; a is char[];"), Is.True, "new char[]{} 应产出 char[]");
            Assert.That(_testHelper.ExecuteScript(
                "var a = new int[]{1,2}; a is int[];"), Is.True);
            // 无初始化器的空数组
            Assert.That(_testHelper.ExecuteScript(
                "var a = new string[]{}; a.Length;"), Is.EqualTo(0));
        }

        [Test]
        public void TypedArray_SplitWithCharArrayOptions()
        {
            // 原字符串验证 FAIL 用例 c02/c04 的验收
            var r2 = _testHelper.ExecuteScript(
                "var a = \"a,,b\".Split(new char[]{','}, System.StringSplitOptions.RemoveEmptyEntries); a.Length;");
            Assert.That(r2, Is.EqualTo(2));
            var r4 = _testHelper.ExecuteScript(
                "var a = \"a,b.c\".Split(new char[]{',', '.'}); a.Length;");
            Assert.That(r4, Is.EqualTo(3));
        }

        [Test]
        public void TypedArray_JoinOverloads()
        {
            // 原字符串验证 FAIL 用例 c05/c07 的验收（params object[] 容错 + string[] 透传）
            Assert.That(_testHelper.ExecuteScript(
                "var l = new List<string>(); l.Add(\"a\"); l.Add(\"b\"); string.Join(\",\", l);"),
                Is.EqualTo("a,b"));
            Assert.That(_testHelper.ExecuteScript(
                "string.Join(\",\", new string[]{\"a\",\"b\"});"), Is.EqualTo("a,b"));
        }

        #endregion

        #region 数组/泛型变量声明

        [Test]
        public void ArrayTypeDeclaration_BuiltinAndDotted()
        {
            Assert.That(_testHelper.ExecuteScript(
                "int[] nums = new int[]{1, 2}; nums[0];"), Is.EqualTo(1));
            Assert.That(_testHelper.ExecuteScript(
                "System.String[] s = new string[]{\"x\"}; s.Length;"), Is.EqualTo(1));
            // 无初始化器
            Assert.That(_testHelper.ExecuteScript(
                "string[] names; names is string[];"), Is.False, "无初始化器为 null");
        }

        [Test]
        public void GenericTypeDeclaration()
        {
            Assert.That(_testHelper.ExecuteScript(
                "List<int> l = new List<int>(); l.Add(42); l[0];"), Is.EqualTo(42));
            Assert.That(_testHelper.ExecuteScript(
                "Dictionary<string, int> d = new Dictionary<string, int>(); d[\"k\"] = 5; d[\"k\"];"),
                Is.EqualTo(5));
        }

        #endregion

        #region is/as 数组后缀

        [Test]
        public void IsAs_ArraySuffix()
        {
            Assert.That(_testHelper.ExecuteScript(
                "var a = new char[]{','}; a is char[];"), Is.True);
            Assert.That(_testHelper.ExecuteScript(
                "var a = new char[]{','}; a is string[];"), Is.False);
            Assert.That(_testHelper.ExecuteScript(
                "var o = new object[]{}; var s = o as object[]; s.Length;"), Is.EqualTo(0));
        }

        #endregion

        #region params 打包容错（失败还原，正确重载接手）

        [Test]
        public void Params_PackFailureFallsThroughToCorrectOverload()
        {
            // List<string> 对 Join(string, params string[]) 不可打包 → 还原 → Join(params object[]) 接手
            Assert.That(_testHelper.ExecuteScript(
                "var l = new List<string>(); l.Add(\"x\"); string.Join(\",\", l);"),
                Is.EqualTo("x"));
        }

        #endregion
    }
}
