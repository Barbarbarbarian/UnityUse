using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
    /// <summary>
    /// Executor 集合相关测试
    /// 包含集合属性、变量成员访问等测试
    /// </summary>
    [TestFixture]
    public class ExecutorCollectionTests {
        private readonly TestHelper _testHelper = new TestHelper();

        #region Collection Property Tests

        [Test]
        public void Executor_List_Length_Property()
        {
            // 测试 List 的 Length 属性（作为 Count 的别名）
            var result = _testHelper.ExecuteScript("var a = new[] { 1, 2, 3 }; a.Length;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_List_Count_Property()
        {
            // 测试 List 的 Count 属性
            var result = _testHelper.ExecuteScript("var a = new[] { 1, 2, 3 }; a.Count;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_EmptyList_Length_Property()
        {
            // 测试空 List 的 Length 属性
            var result = _testHelper.ExecuteScript("var a = new[] { }; a.Length;");
            Assert.AreEqual(0, result);
        }

        [Test]
        public void Executor_List_Length_InExpression()
        {
            // 测试在表达式中使用 Length
            var result = _testHelper.ExecuteScript("var a = new[] { 1, 2, 3, 4, 5 }; a.Length * 2;");
            Assert.AreEqual(10, result);
        }

        [Test]
        public void Executor_List_Length_InCondition()
        {
            // 测试在条件中使用 Length（使用三元表达式返回值）
            var result = _testHelper.ExecuteScript("var a = new[] { 1, 2 }; a.Length > 0 ? 1 : 0;");
            Assert.AreEqual(1, result);
        }

        #endregion

        #region Variable Member Access Tests

        [Test]
        public void Executor_VariableMemberAccess_NotConfusedWithType()
        {
            // 测试变量成员访问不会被误解析为类型名
            // "Length" 也是一个类型 (UnityEngine.UIElements.Length)
            // 但这里应该解析为变量的属性
            var result = _testHelper.ExecuteScript("var items = new[] { 1, 2, 3 }; items.Length;");
            Assert.AreEqual(3, result);
            Assert.IsNotInstanceOf<UnityUse.ScriptExecutor.TypeReference>(result);
        }

        [Test]
        public void Executor_VariableMemberAccess_Chained()
        {
            // 测试链式成员访问（字典用索引器语法）
            var result = _testHelper.ExecuteScript("var obj = new { data = new[] { 1, 2, 3 } }; obj[\"data\"].Length;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_NamespaceRootedChain_InstanceMemberNotShadowedByTypeName()
        {
            // 2026-10-23 修复：命名空间根链的中段与全局类型短名撞名（Length ↔
            // UnityEngine.UIElements.Length）时不得遮蔽前段产出值的实例成员（string.Length）。
            // 此前右侧收缩扫描把裸 "Length" 经唯一后缀兜底解析成类型，整条链坍缩为
            // TypeReference，ToString() 报 "Method not found on type ...Length: static ToString()"
            var chained = _testHelper.ExecuteScript(
                "return UnityEngine.SystemInfo.deviceUniqueIdentifier.Length.ToString();");
            var split = _testHelper.ExecuteScript(
                "var id = UnityEngine.SystemInfo.deviceUniqueIdentifier;\nreturn id.Length.ToString();");
            Assert.IsInstanceOf<string>(chained);
            Assert.AreEqual(split, chained);
            Assert.IsTrue(int.Parse((string)chained) > 0);
        }

        [Test]
        public void Executor_NamespaceRootedChain_MultiHopValueMode()
        {
            // 更深的值空间链（string→int→string→int）：成员段之后全部按值模式逐段求值
            var chained = _testHelper.ExecuteScript(
                "return UnityEngine.SystemInfo.deviceUniqueIdentifier.Length.ToString().Length.ToString();");
            var split = _testHelper.ExecuteScript(
                "var id = UnityEngine.SystemInfo.deviceUniqueIdentifier;\nvar n = id.Length.ToString();\nreturn n.Length.ToString();");
            Assert.AreEqual(split, chained);
        }

        [Test]
        public void Executor_NamespaceRootedChain_SingleMemberRemainder_Unchanged()
        {
            // 修复必须保持的单段成员余量行为：类型+单成员（静态属性直读 / StaticMemberReference
            // 供方法调用）与命名空间根链（UnityEngine.SceneManagement.SceneManager.GetActiveScene）
            var timeScale = _testHelper.ExecuteScript("return UnityEngine.Time.timeScale;");
            Assert.IsInstanceOf<float>(timeScale);

            var sceneName = _testHelper.ExecuteScript(
                "return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;");
            Assert.IsInstanceOf<string>(sceneName);
        }

        #endregion

        #region New Array With Size Expression Tests

        [Test]
        public void Executor_NewArray_FixedSize()
        {
            // 测试固定大小数组创建
            var result = _testHelper.ExecuteScript("var arr = new int[5]; arr.Length;");
            Assert.AreEqual(5, result);
        }

        [Test]
        public void Executor_NewArray_VariableSize()
        {
            // 测试变量大小数组创建
            var result = _testHelper.ExecuteScript("var count = 3; var arr = new int[count]; arr.Length;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_NewArray_ExpressionSize()
        {
            // 测试表达式大小数组创建
            var result = _testHelper.ExecuteScript("var base = 2; var arr = new int[base + 3]; arr.Length;");
            Assert.AreEqual(5, result);
        }

        [Test]
        public void Executor_NewArray_WithInitializers()
        {
            // 测试带初始化器的大小数组
            var result = _testHelper.ExecuteScript("var arr = new int[3] { 10, 20, 30 }; arr[1];");
            Assert.AreEqual(20, result);
        }

        [Test]
        public void Executor_NewArray_TypeIsArray()
        {
            // 测试创建的是真正的数组类型
            var result = _testHelper.ExecuteScript("var arr = new int[3]; arr.GetType().IsArray;");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void Executor_NewArray_DefaultValues()
        {
            // 测试数组元素默认值
            var result = _testHelper.ExecuteScript("var arr = new int[3]; arr[0];");
            Assert.AreEqual(0, result);
        }

        #endregion

        #region ForEach Iterability Tests (2026-10)

        [Test]
        public void ForEach_NonIterableGameObject_ThrowsWithGuidance() {
            // agent 自然笔误（正确应为 .transform）：此前静默迭代零次、脚本"成功"（真 C# 为 CS1579）
            var parent = new UnityEngine.GameObject("fe_nonit_parent");
            try {
                var ex = Assert.Throws<ScriptRuntimeException>(
                    () => _testHelper.ExecuteScript("var n = 0;\nforeach (Transform x in GameObject.Find(\"fe_nonit_parent\")) {\n    n++;\n}\nreturn n;"));
                StringAssert.Contains("not iterable", ex.Message);
                StringAssert.Contains(".transform", ex.Message);
                StringAssert.Contains("GetComponents", ex.Message);
            } finally {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public void ForEach_TransformChildren_StillIterates() {
            var parent = new UnityEngine.GameObject("fe_ok_parent");
            var child = new UnityEngine.GameObject("fe_ok_child");
            child.transform.SetParent(parent.transform, false);
            try {
                var result = _testHelper.ExecuteScript(
                    "var n = 0;\nforeach (Transform c in GameObject.Find(\"fe_ok_parent\").transform) {\n    n++;\n}\nreturn n;");
                Assert.AreEqual(1, result);
            } finally {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public void ForEach_TypedAnnotation_Mismatch_Throws() {
            // 类型标注此前解析进 AST 后被静默丢弃（CS0030 等价），错型 item 带错误类型进循环体
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript(
                    "var l = new System.Collections.Generic.List<string>();\nl.Add(\"x\");\nforeach (Transform c in l) {\n}\nreturn 1;"));
            StringAssert.Contains("foreach type mismatch", ex.Message);
            StringAssert.Contains("String", ex.Message);
            StringAssert.Contains("Transform", ex.Message);
            StringAssert.Contains("CS0030", ex.Message);
        }

        [Test]
        public void ForEach_TypedAnnotation_UnresolvableType_Throws() {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript(
                    "var l = new System.Collections.Generic.List<int>();\nforeach (NoSuchTypeHere c in l) {\n}\nreturn 1;"));
            StringAssert.Contains("NoSuchTypeHere", ex.Message);
        }

        [Test]
        public void Declaration_TypeMismatch_ThrowsWithCSharpErrorCode() {
            // 声明位此前静默收下不兼容值（int x = 1.5f 持 float），后续赋值反而报错——行为撕裂
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("int x = 1.5f;\nreturn x;"));
            StringAssert.Contains("Cannot implicitly convert 'Single' to 'Int32'", ex.Message);
            // 数值窄化在 C# 是 CS0266（csc 实测）；CS0029 是"转换不存在"的那一类（如 int → string）
            StringAssert.Contains("CS0266", ex.Message);

            var nonNumeric = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("int y = 0;\ny = \"1\";\nreturn y;"));
            StringAssert.Contains("Cannot implicitly convert 'String' to 'Int32'", nonNumeric.Message);
            StringAssert.Contains("CS0029", nonNumeric.Message);

            // 隐式数值转换（int→float）仍正常，且变量真的是 Single（NU-112）
            var ok = _testHelper.ExecuteScript("float f = 1;\nreturn f;");
            Assert.AreEqual(1f, ok);
            Assert.IsInstanceOf<float>(ok);
        }

        [Test]
        public void Destroy_NonObjectArgument_ThrowsInsteadOfSilentNoOp() {
            // Destroy("string") 此前静默 no-op、脚本"成功"（2026-10 静默审计 A1）
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("Destroy(\"just-a-string\");\nreturn 1;"));
            StringAssert.Contains("Destroy expects a UnityEngine.Object", ex.Message);
            StringAssert.Contains("String", ex.Message);

            // Destroy(null) 与 Unity 语义一致：合法 no-op，不报错
            var ok = _testHelper.ExecuteScript("var s = null;\nDestroy(s);\nreturn \"null-ok\";");
            Assert.AreEqual("null-ok", ok);
        }

        #endregion
    }
}
