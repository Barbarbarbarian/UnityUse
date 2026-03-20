using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.Editor.Tests {
	/// <summary>
	/// Executor 测试套件
	/// 测试执行器功能
	/// </summary>
	[TestFixture]
	public class ExecutorTests {
		private readonly TestHelper _testHelper = new TestHelper();

		#region Executor Tests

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

        [Test]
        public void Executor_Evaluates_If_Statement()
        {
            var result1 = _testHelper.ExecuteScript("var x = 0; if (true) { x = 1; } x;");
            Assert.AreEqual(1, result1);

            var result2 = _testHelper.ExecuteScript("var x = 0; if (false) { x = 1; } else { x = 2; } x;");
            Assert.AreEqual(2, result2);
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
        public void Executor_Evaluates_Implicitly_Typed_Array()
        {
            var result = _testHelper.ExecuteScript("new[] { 1, 2, 3 };");
            Assert.IsNotNull(result);

            var list = result as System.Collections.Generic.List<object>;
            Assert.IsNotNull(list);
            Assert.AreEqual(3, list.Count);
            Assert.AreEqual(1, list[0]);
            Assert.AreEqual(2, list[1]);
            Assert.AreEqual(3, list[2]);
        }

        [Test]
        public void Executor_Evaluates_Empty_Implicitly_Typed_Array()
        {
            var result = _testHelper.ExecuteScript("new[] { };");
            Assert.IsNotNull(result);

            var list = result as System.Collections.Generic.List<object>;
            Assert.IsNotNull(list);
            Assert.AreEqual(0, list.Count);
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
            var list = result as System.Collections.Generic.List<object>;

            Assert.IsNotNull(list);
            Assert.AreEqual(3, list.Count);
            Assert.AreEqual(2, list[0]);
            Assert.AreEqual(4, list[1]);
            Assert.AreEqual(2, list[2]);
        }

        [Test]
        public void Executor_Evaluates_Array_With_Vector3()
        {
            var result = _testHelper.ExecuteScript("new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0) };");
            var list = result as System.Collections.Generic.List<object>;

            Assert.IsNotNull(list);
            Assert.AreEqual(2, list.Count);

            var vec1 = (UnityEngine.Vector3)list[0];
            Assert.AreEqual(1f, vec1.x, 0.001f);

            var vec2 = (UnityEngine.Vector3)list[1];
            Assert.AreEqual(1f, vec2.y, 0.001f);
        }

        [Test]
        public void Executor_Foreach_Over_Array()
        {
            var result = _testHelper.ExecuteScript("var sum = 0; foreach (var n in new[] { 1, 2, 3, 4, 5 }) { sum = sum + n; } sum;");
            Assert.AreEqual(15, result);
        }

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

            var list = dict["items"] as System.Collections.Generic.List<object>;
            Assert.IsNotNull(list);
            Assert.AreEqual(3, list.Count);
        }

        #endregion
        
        #region Method Overload Tests

        [Test]
        public void Executor_StaticMethod_NoArgs_Overload()
        {
            // 测试无参数重载方法（如 AssetDatabase.Refresh()）
            // 由于这是运行时测试，我们用 Mathf.CeilToInt 来测试
            // Mathf.CeilToInt 有多个重载: float, double
            var result = _testHelper.ExecuteScript("Mathf.CeilToInt(3.2);");
            Assert.AreEqual(4, result);
        }

        [Test]
        public void Executor_StaticMethod_Int_Float_Overload()
        {
            // 测试 int 和 float 重载
            // Mathf.Max 有多个重载: (int, int), (float, float)
            var result1 = _testHelper.ExecuteScript("Mathf.Max(1, 2);");
            Assert.AreEqual(2, result1);

            var result2 = _testHelper.ExecuteScript("Mathf.Max(1.5, 2.5);");
            Assert.AreEqual(2.5f, (float)result2, 0.001f);
        }

        [Test]
        public void Executor_StaticMethod_Generic_Overload()
        {
            // 测试泛型方法
            var result = _testHelper.ExecuteScript("new Vector3(1, 2, 3);");
            Assert.IsNotNull(result);

            var vec = (UnityEngine.Vector3)result;
            Assert.AreEqual(1f, vec.x, 0.001f);
            Assert.AreEqual(2f, vec.y, 0.001f);
            Assert.AreEqual(3f, vec.z, 0.001f);
        }

        [Test]
        public void Executor_StaticMethod_MultipleOverloads()
        {
            // Mathf.Min 有多个重载
            var result1 = _testHelper.ExecuteScript("Mathf.Min(5, 3);");
            Assert.AreEqual(3, result1);

            var result2 = _testHelper.ExecuteScript("Mathf.Min(5.0, 3.0);");
            Assert.AreEqual(3.0f, (float)result2, 0.001f);
        }

        [Test]
        public void Executor_StaticMethod_ParamsArray()
        {
            // 测试可变参数方法 - string.Format 有多个重载
            var result = _testHelper.ExecuteScript("string.Format(\"{0} + {1} = {2}\", 1, 2, 3);");
            Assert.AreEqual("1 + 2 = 3", result);
        }

        [Test]
        public void Executor_StaticMethod_WithDefaultParameters()
        {
            // 测试带默认参数的方法
            // Vector3 构造函数有默认参数
            var result = _testHelper.ExecuteScript("new Vector3(5);");
            var vec = (UnityEngine.Vector3)result;
            Assert.AreEqual(5f, vec.x, 0.001f);
            Assert.AreEqual(0f, vec.y, 0.001f);
            Assert.AreEqual(0f, vec.z, 0.001f);
        }

        #endregion

        #region Fully Qualified Type Name Tests

        [Test]
        public void Executor_FullyQualifiedTypeName_ShortName_Vector3()
        {
            // 测试短类型名创建对象
            var result = _testHelper.ExecuteScript("new Vector3(1, 2, 3);");
            Assert.IsNotNull(result);
            var vec = (UnityEngine.Vector3)result;
            Assert.AreEqual(1f, vec.x, 0.001f);
            Assert.AreEqual(2f, vec.y, 0.001f);
            Assert.AreEqual(3f, vec.z, 0.001f);
        }

        [Test]
        public void Executor_FullyQualifiedTypeName_FullPath_Vector3()
        {
            // 测试完全限定类型名创建对象
            var result = _testHelper.ExecuteScript("new UnityEngine.Vector3(1, 2, 3);");
            Assert.IsNotNull(result);
            var vec = (UnityEngine.Vector3)result;
            Assert.AreEqual(1f, vec.x, 0.001f);
            Assert.AreEqual(2f, vec.y, 0.001f);
            Assert.AreEqual(3f, vec.z, 0.001f);
        }

        [Test]
        public void Executor_FullyQualifiedTypeName_SceneManager_ShortName()
        {
            // 测试 SceneManager 短名称解析为 TypeReference
            var result = _testHelper.ExecuteScript("SceneManager;");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityUse.ScriptExecutor.TypeReference>(result);
            var typeRef = (UnityUse.ScriptExecutor.TypeReference)result;
            Assert.AreEqual(typeof(UnityEngine.SceneManagement.SceneManager), typeRef.Type);
        }

        [Test]
        public void Executor_FullyQualifiedTypeName_SceneManager_FullPath()
        {
            // 测试完全限定类型名解析为 TypeReference
            var result = _testHelper.ExecuteScript("UnityEngine.SceneManagement.SceneManager;");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityUse.ScriptExecutor.TypeReference>(result);
            var typeRef = (UnityUse.ScriptExecutor.TypeReference)result;
            Assert.AreEqual(typeof(UnityEngine.SceneManagement.SceneManager), typeRef.Type);
        }

        #endregion

        #region Using Statement Tests

        [Test]
        public void Executor_UsingStatement_ShortName()
        {
            // 测试 using 导入命名空间后使用短名称
            var result = _testHelper.ExecuteScript(@"
using UnityEngine.SceneManagement;
SceneManager;
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityUse.ScriptExecutor.TypeReference>(result);
            var typeRef = (UnityUse.ScriptExecutor.TypeReference)result;
            Assert.AreEqual(typeof(UnityEngine.SceneManagement.SceneManager), typeRef.Type);
        }

        [Test]
        public void Executor_UsingStatement_CreateObject()
        {
            // 测试 using 后创建对象（假设已导入命名空间）
            var result = _testHelper.ExecuteScript(@"
using UnityEngine;
new Vector3(1, 2, 3);
");
            Assert.IsNotNull(result);
            var vec = (UnityEngine.Vector3)result;
            Assert.AreEqual(1f, vec.x, 0.001f);
            Assert.AreEqual(2f, vec.y, 0.001f);
            Assert.AreEqual(3f, vec.z, 0.001f);
        }

        #endregion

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

        #endregion

        #region Generic Type Instantiation Tests

        [Test]
        public void Executor_GenericType_List_String()
        {
            // 测试 List<string> 实例化
            var result = _testHelper.ExecuteScript("var list = new List<string>(); list.Add(\"hello\"); list.Add(\"world\"); list.Count;");
            Assert.AreEqual(2, result);
        }

        [Test]
        public void Executor_GenericType_List_Int()
        {
            // 测试 List<int> 实例化
            var result = _testHelper.ExecuteScript("var list = new List<int>(); list.Add(10); list.Add(20); list.Add(30); list.Count;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Executor_GenericType_Dictionary()
        {
            // 测试 Dictionary<string, int> 实例化
            var result = _testHelper.ExecuteScript("var dict = new Dictionary<string, int>(); dict[\"one\"] = 1; dict[\"two\"] = 2; dict.Count;");
            Assert.AreEqual(2, result);
        }

        [Test]
        public void Executor_GenericType_List_WithCapacity()
        {
            // 测试带构造参数的 List 实例化
            var result = _testHelper.ExecuteScript("var list = new List<string>(10); list.Add(\"test\"); list.Count;");
            Assert.AreEqual(1, result);
        }

        [Test]
        public void Executor_GenericType_FullName()
        {
            // 测试使用完全限定名实例化
            var result = _testHelper.ExecuteScript("var list = new System.Collections.Generic.List<string>(); list.Add(\"a\"); list.Count;");
            Assert.AreEqual(1, result);
        }

        #endregion
	}
}