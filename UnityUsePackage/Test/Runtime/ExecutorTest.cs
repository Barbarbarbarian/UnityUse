using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.Test {
    /// <summary>
    /// Executor 核心测试
    /// 包含基本表达式、控制流、变量、匿名对象等测试
    /// </summary>
    [TestFixture]
    public class ExecutorTests {
        private readonly TestHelper _testHelper = new TestHelper();

        #region Basic Expression Tests

        [Test]
        public void Executor_Evaluates_Arithmetic()
        {
            var result = _testHelper.ExecuteScript("1 + 2 * 3;");
            Assert.AreEqual(7, result);
        }

        [Test]
        public void Executor_Evaluates_Comparison()
        {
            Assert.AreEqual(true, _testHelper.ExecuteScript("1 < 2;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("2 <= 2;"));
            Assert.AreEqual(false, _testHelper.ExecuteScript("3 > 5;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("5 >= 5;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("1 == 1;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("1 != 2;"));
        }

        [Test]
        public void Executor_Comparison_After_MemberAccess()
        {
            // 回归：.Member < expr 不应被误认为泛型方法调用
            Assert.AreEqual(true, _testHelper.ExecuteScript("var v = new Vector3(1, 2, 3); var t = new Vector3(2, 0, 0); v.x < t.x;"));
            Assert.AreEqual(false, _testHelper.ExecuteScript("var v = new Vector3(1, 2, 3); v.x > v.x * 2;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("var s = \"hello\"; s.Length < 10;"));
        }

        [Test]
        public void Executor_Evaluates_Logical_Operators()
        {
            Assert.AreEqual(true, _testHelper.ExecuteScript("true && true;"));
            Assert.AreEqual(false, _testHelper.ExecuteScript("true && false;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("false || true;"));
            Assert.AreEqual(false, _testHelper.ExecuteScript("false || false;"));
            Assert.AreEqual(true, _testHelper.ExecuteScript("!false;"));
        }

        [Test]
        public void Executor_Evaluates_Conditional_Expression()
        {
            // 基本三元运算符
            Assert.AreEqual(1, _testHelper.ExecuteScript("true ? 1 : 0;"));
            Assert.AreEqual(0, _testHelper.ExecuteScript("false ? 1 : 0;"));

            // 带表达式
            Assert.AreEqual(10, _testHelper.ExecuteScript("5 > 3 ? 10 : 20;"));
            Assert.AreEqual(20, _testHelper.ExecuteScript("5 < 3 ? 10 : 20;"));
        }

        [Test]
        public void Executor_Evaluates_Nested_Conditional()
        {
            // 嵌套三元 (右结合)
            var result1 = _testHelper.ExecuteScript("true ? 2 : false ? 4 : 5;");
            Assert.AreEqual(2, result1, "First condition true, should return 2");

            var result2 = _testHelper.ExecuteScript("false ? 2 : true ? 4 : 5;");
            Assert.AreEqual(4, result2, "First false, second true, should return 4");

            var result3 = _testHelper.ExecuteScript("false ? 2 : false ? 4 : 5;");
            Assert.AreEqual(5, result3, "Both false, should return 5");
        }

        [Test]
        public void Executor_Evaluates_String_Operations()
        {
            var result = _testHelper.ExecuteScript("\"hello\" + \" \" + \"world\";");
            Assert.AreEqual("hello world", result);
        }

        #endregion

        #region Variable Tests

        [Test]
        public void Executor_Evaluates_Variables()
        {
            var result = _testHelper.ExecuteScript("var x = 10; var y = 20; x + y;");
            Assert.AreEqual(30, result);
        }

        [Test]
        public void Executor_Evaluates_Assignments()
        {
            var result = _testHelper.ExecuteScript("var x = 10; x = 20; x;");
            Assert.AreEqual(20, result);
        }

        [Test]
        public void Executor_Evaluates_Increment_Decrement()
        {
            // 后缀
            var result1 = _testHelper.ExecuteScript("var i = 5; i++;");
            Assert.AreEqual(5, result1, "Post-increment returns old value");

            // 前缀
            var result2 = _testHelper.ExecuteScript("var i = 5; ++i;");
            Assert.AreEqual(6, result2, "Pre-increment returns new value");
        }

        #endregion

        #region Control Flow Tests

        [Test]
        public void Executor_Evaluates_If_Statement()
        {
            var result1 = _testHelper.ExecuteScript("var x = 0; if (true) { x = 1; } x;");
            Assert.AreEqual(1, result1);

            var result2 = _testHelper.ExecuteScript("var x = 0; if (false) { x = 1; } else { x = 2; } x;");
            Assert.AreEqual(2, result2);
        }

        [Test]
        public void Executor_Evaluates_For_Loop()
        {
            var result = _testHelper.ExecuteScript("var sum = 0; for (var i = 1; i <= 5; i++) { sum = sum + i; } sum;");
            Assert.AreEqual(15, result); // 1+2+3+4+5 = 15
        }

        [Test]
        public void Executor_Evaluates_While_Loop()
        {
            var result = _testHelper.ExecuteScript("var i = 0; var sum = 0; while (i < 5) { sum = sum + i; i++; } sum;");
            Assert.AreEqual(10, result); // 0+1+2+3+4 = 10
        }

        [Test]
        public void Executor_Foreach_Over_Array()
        {
            var result = _testHelper.ExecuteScript("var sum = 0; foreach (var n in new[] { 1, 2, 3, 4, 5 }) { sum = sum + n; } sum;");
            Assert.AreEqual(15, result);
        }

        [Test]
        public void Executor_Foreach_With_Explicit_Type()
        {
            // 显式类型标注为装饰性，不影响执行
            var result = _testHelper.ExecuteScript("var sum = 0; foreach (int n in new[] { 1, 2, 3, 4, 5 }) { sum = sum + n; } sum;");
            Assert.AreEqual(15, result);
        }

        #endregion

        #region Unity Object Tests

        [Test]
        public void Executor_Evaluates_New_Expression()
        {
            var result = _testHelper.ExecuteScript("new Vector3(1, 2, 3);");
            Assert.IsNotNull(result);

            var vec = result as UnityEngine.Vector3?;
            Assert.IsTrue(vec.HasValue);
            Assert.AreEqual(1f, vec.Value.x, 0.001f);
            Assert.AreEqual(2f, vec.Value.y, 0.001f);
            Assert.AreEqual(3f, vec.Value.z, 0.001f);
        }

        [Test]
        public void Executor_Evaluates_Unity_Object_Implicit_Bool()
        {
            // 测试 Unity 对象的隐式 bool 转换（与 C# 行为一致）
            // UnityEngine.Object 有 implicit operator bool

            // 非空对象为 true
            var result1 = _testHelper.ExecuteScript("var go = new GameObject(\"Test\"); if (go) { 1; } else { 0; }");
            Assert.AreEqual(1, result1);

            // null 为 false
            var result2 = _testHelper.ExecuteScript("GameObject go = null; if (go) { 1; } else { 0; }");
            Assert.AreEqual(0, result2);

            // 三元表达式
            var result3 = _testHelper.ExecuteScript("var go = new GameObject(\"Test\"); go ? \"exists\" : \"null\";");
            Assert.AreEqual("exists", result3);

            // 逻辑运算
            var result4 = _testHelper.ExecuteScript("var go = new GameObject(\"Test\"); go && true;");
            Assert.AreEqual(true, result4);
        }

        #endregion

        #region Array Tests

        [Test]
        public void Executor_Evaluates_Implicitly_Typed_Array()
        {
            var result = _testHelper.ExecuteScript("new[] { 1, 2, 3 };");
            Assert.IsNotNull(result);

            // NU-108（1.1.0 行为变更）：同型元素推断强类型数组（C# 对齐），不再恒 object[]
            var array = result as int[];
            Assert.IsNotNull(array, "same-type elements must infer a typed array");
            Assert.AreEqual(3, array.Length);
            Assert.AreEqual(1, array[0]);
            Assert.AreEqual(2, array[1]);
            Assert.AreEqual(3, array[2]);
        }

        [Test]
        public void Executor_Evaluates_Empty_Implicitly_Typed_Array()
        {
            var result = _testHelper.ExecuteScript("new[] { };");
            Assert.IsNotNull(result);

            // 空数组无候选类型 → object[] 回退（C# 是 CS0826，UCMD 宽松）
            var array = result as object[];
            Assert.IsNotNull(array);
            Assert.AreEqual(0, array.Length);
        }

        [Test]
        public void Executor_Evaluates_Array_Access()
        {
            var result = _testHelper.ExecuteScript("var arr = new[] { 10, 20, 30 }; arr[1];");
            Assert.AreEqual(20, result);
        }

        [Test]
        public void Executor_Evaluates_Array_With_Expressions()
        {
            var result = _testHelper.ExecuteScript("new[] { 1 + 1, 2 * 2, 3 - 1 };");
            var array = result as int[];

            Assert.IsNotNull(array);
            Assert.AreEqual(3, array.Length);
            Assert.AreEqual(2, array[0]);
            Assert.AreEqual(4, array[1]);
            Assert.AreEqual(2, array[2]);
        }

        [Test]
        public void Executor_InferredArrayType_NumericWidening_ToDouble()
        {
            // int+double → double[]（C# 同款），且 int 元素真实转换为 Double
            var result = _testHelper.ExecuteScript("new[] { 1, 2.5 };");
            var array = result as double[];
            Assert.IsNotNull(array, "int+double must widen to double[]");
            Assert.AreEqual(2, array.Length);
            Assert.AreEqual(1d, array[0]);
            Assert.AreEqual(2.5d, array[1]);
        }

        [Test]
        public void Executor_InferredArrayType_IntLong_WidensToLong()
        {
            var result = _testHelper.ExecuteScript("var big = Convert.ToInt64(5); new[] { 1, big };");
            var array = result as long[];
            Assert.IsNotNull(array, "int+long must widen to long[]");
            Assert.AreEqual(1L, array[0]);
            Assert.AreEqual(5L, array[1]);
        }

        [Test]
        public void Executor_InferredArrayType_UintInt_NoCommonCandidate_FallsBack()
        {
            // uint 与 int 互不可达（C# CS0826）→ object[] 回退
            var result = _testHelper.ExecuteScript("var u = Convert.ToUInt32(1); new[] { u, 2 };");
            var array = result as object[];
            Assert.IsNotNull(array, "uint+int has no implicit common type - object[] fallback");
            Assert.AreEqual(2, array.Length);
        }

        [Test]
        public void Executor_InferredArrayType_StringWithNull_InfersString()
        {
            var result = _testHelper.ExecuteScript("new[] { \"x\", null };");
            var array = result as string[];
            Assert.IsNotNull(array, "null adopts the reference element type (C# same)");
            Assert.AreEqual("x", array[0]);
            Assert.IsNull(array[1]);
        }

        [Test]
        public void Executor_InferredArrayType_ValueTypeWithNull_FallsBackToObjectArray()
        {
            // int+null：C# 是 CS0037（null 进不了值类型槽）→ UCMD 宽松回退 object[]
            var result = _testHelper.ExecuteScript("new[] { 1, null };");
            var array = result as object[];
            Assert.IsNotNull(array);
            Assert.AreEqual(1, array[0]);
            Assert.IsNull(array[1]);
        }

        [Test]
        public void Executor_InferredArrayType_Heterogeneous_FallsBackToObjectArray()
        {
            var result = _testHelper.ExecuteScript("new[] { 1, \"a\" };");
            var array = result as object[];
            Assert.IsNotNull(array, "heterogeneous elements keep the object[] form (C# CS0826, UCMD lenient)");
            Assert.AreEqual(2, array.Length);
            Assert.AreEqual(1, array[0]);
            Assert.AreEqual("a", array[1]);
        }

        [Test]
        public void Executor_InferredArrayType_SameEnumType_InfersTypedArray()
        {
            var result = _testHelper.ExecuteScript(
                "var a = System.StringComparison.Ordinal; var b = System.StringComparison.CurrentCulture; new[] { a, b };");
            var array = result as System.StringComparison[];
            Assert.IsNotNull(array, "same enum type infers a typed enum array");
            Assert.AreEqual(System.StringComparison.Ordinal, array[0]);
            Assert.AreEqual(System.StringComparison.CurrentCulture, array[1]);
        }

        [Test]
        public void Executor_Evaluates_Array_With_Vector3()
        {
            var result = _testHelper.ExecuteScript("new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0) };");
            var array = result as UnityEngine.Vector3[];

            Assert.IsNotNull(array);
            Assert.AreEqual(2, array.Length);

            Assert.AreEqual(1f, array[0].x, 0.001f);
            Assert.AreEqual(1f, array[1].y, 0.001f);
        }

        #endregion

        #region As Expression Tests

        [Test]
        public void Executor_Evaluates_As_Expression_With_Vector3()
        {
            // 测试 as 类型转换: new Vector3(1, 2, 3) as Vector3
            var result = _testHelper.ExecuteScript("new Vector3(1, 2, 3) as Vector3;");
            Assert.IsNotNull(result);

            var vec = (UnityEngine.Vector3)result;
            Assert.AreEqual(1f, vec.x, 0.001f);
            Assert.AreEqual(2f, vec.y, 0.001f);
            Assert.AreEqual(3f, vec.z, 0.001f);
        }

        [Test]
        public void Executor_Evaluates_As_Expression_Type_Mismatch()
        {
            // 测试类型不匹配时返回 null
            var result = _testHelper.ExecuteScript("42 as Vector3;");
            Assert.IsNull(result, "Type mismatch should return null");
        }

        [Test]
        public void Executor_Evaluates_As_Expression_With_Null()
        {
            // 测试 null as Type 返回 null
            var result = _testHelper.ExecuteScript("null as GameObject;");
            Assert.IsNull(result);
        }

        #endregion

        #region Anonymous Object Tests

        [Test]
        public void Executor_Evaluates_Empty_Anonymous_Object()
        {
            var result = _testHelper.ExecuteScript("new { };");
            Assert.IsNotNull(result);

            var dict = result as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(dict);
            Assert.AreEqual(0, dict.Count);
        }

        [Test]
        public void Executor_Evaluates_Anonymous_Object()
        {
            var result = _testHelper.ExecuteScript("new { name = \"Hero\", level = 5, active = true };");
            Assert.IsNotNull(result);

            var dict = result as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(dict);
            Assert.AreEqual(3, dict.Count);
            Assert.AreEqual("Hero", dict["name"]);
            Assert.AreEqual(5, dict["level"]);
            Assert.AreEqual(true, dict["active"]);
        }


        [Test]
        public void Executor_Evaluates_Nested_Anonymous_Object()
        {
            var result = _testHelper.ExecuteScript("new { player = new { name = \"Test\", stats = new { hp = 100 } } };");
            Assert.IsNotNull(result);

            var outer = result as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(outer);

            var player = outer["player"] as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(player);
            Assert.AreEqual("Test", player["name"]);

            var stats = player["stats"] as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(stats);
            Assert.AreEqual(100, stats["hp"]);
        }

        [Test]
        public void Executor_Evaluates_Anonymous_Object_Access()
        {
            var result = _testHelper.ExecuteScript("var config = new { x = 10, y = 20 }; config[\"x\"];");
            Assert.AreEqual(10, result);
        }

        [Test]
        public void Executor_Evaluates_Anonymous_Object_Dot_Access()
        {
            // 测试点号语法访问匿名对象（C# 兼容语法）
            var result = _testHelper.ExecuteScript("var config = new { x = 10, y = 20 }; config.x;");
            Assert.AreEqual(10, result);

            var result2 = _testHelper.ExecuteScript("var player = new { name = \"Hero\", level = 5 }; player.name;");
            Assert.AreEqual("Hero", result2);
        }

        [Test]
        public void Executor_Evaluates_Anonymous_Object_Dot_Access_Nested()
        {
            // 测试嵌套匿名对象的点号访问
            var result = _testHelper.ExecuteScript("var obj = new { inner = new { value = 42 } }; obj.inner.value;");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void Executor_Evaluates_Anonymous_Object_Dot_Assignment()
        {
            // 测试点号语法修改匿名对象的值
            var result = _testHelper.ExecuteScript("var config = new { x = 10 }; config.x = 20; config.x;");
            Assert.AreEqual(20, result);
        }

        [Test]
        public void Executor_Evaluates_Anonymous_Object_With_Vector3()
        {
            var result = _testHelper.ExecuteScript("new { position = new Vector3(1, 2, 3) };");
            Assert.IsNotNull(result);

            var dict = result as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(dict);

            var vec = (UnityEngine.Vector3)dict["position"];
            Assert.AreEqual(1f, vec.x, 0.001f);
            Assert.AreEqual(2f, vec.y, 0.001f);
            Assert.AreEqual(3f, vec.z, 0.001f);
        }

        [Test]
        public void Executor_Evaluates_Anonymous_Object_With_Array()
        {
            var result = _testHelper.ExecuteScript("new { items = new[] { 1, 2, 3 } };");
            Assert.IsNotNull(result);

            var dict = result as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(dict);

            // NU-108：匿名对象属性里同型数组同样推断强类型（不再恒 object[]）
            var array = dict["items"] as int[];
            Assert.IsNotNull(array);
            Assert.AreEqual(3, array.Length);
        }

        #endregion
    }
}
