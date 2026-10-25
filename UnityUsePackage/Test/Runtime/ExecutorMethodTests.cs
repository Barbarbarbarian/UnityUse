using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test {
    /// <summary>
    /// Executor 方法相关测试
    /// 包含方法重载、反射回退等测试
    /// </summary>
    [TestFixture]
    public class ExecutorMethodTests {
        private readonly TestHelper _testHelper = new TestHelper();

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

        #region Reflection Fallback Tests (UnityMethodInvoker 兜不住的场景)

        [Test]
        public void Executor_Reflection_StringMethod_ToUpper()
        {
            // 字符串方法通过反射调用
            var result = _testHelper.ExecuteScript("\"hello\".ToUpper();");
            Assert.AreEqual("HELLO", result);
        }

        [Test]
        public void Executor_Reflection_StringMethod_Substring()
        {
            // 带参数的字符串方法
            var result = _testHelper.ExecuteScript("\"hello world\".Substring(0, 5);");
            Assert.AreEqual("hello", result);
        }

        [Test]
        public void Executor_Reflection_StringMethod_Contains()
        {
            var result = _testHelper.ExecuteScript("\"hello world\".Contains(\"world\");");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void Executor_Reflection_StringMethod_Replace()
        {
            var result = _testHelper.ExecuteScript("\"hello\".Replace(\"l\", \"L\");");
            Assert.AreEqual("heLLo", result);
        }

        [Test]
        public void Executor_Reflection_StringMethod_Trim()
        {
            var result = _testHelper.ExecuteScript("\"  hello  \".Trim();");
            Assert.AreEqual("hello", result);
        }

        [Test]
        public void Executor_Reflection_ListMethod_Contains()
        {
            // List<T> 的 Contains 方法通过反射调用
            var result = _testHelper.ExecuteScript("var list = new List<int>(); list.Add(1); list.Add(2); list.Contains(2);");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void Executor_Reflection_ListMethod_IndexOf()
        {
            var result = _testHelper.ExecuteScript("var list = new List<string>(); list.Add(\"a\"); list.Add(\"b\"); list.IndexOf(\"b\");");
            Assert.AreEqual(1, result);
        }

        [Test]
        public void Executor_Reflection_ListMethod_RemoveAt()
        {
            var result = _testHelper.ExecuteScript("var list = new List<int>(); list.Add(10); list.Add(20); list.RemoveAt(0); list.Count;");
            Assert.AreEqual(1, result);
        }

        [Test]
        public void Executor_Reflection_ListMethod_Clear()
        {
            var result = _testHelper.ExecuteScript("var list = new List<int>(); list.Add(1); list.Add(2); list.Clear(); list.Count;");
            Assert.AreEqual(0, result);
        }

        [Test]
        public void Executor_Reflection_DictionaryMethod_ContainsKey()
        {
            var result = _testHelper.ExecuteScript("var dict = new Dictionary<string, int>(); dict[\"a\"] = 1; dict.ContainsKey(\"a\");");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void Executor_Reflection_DictionaryMethod_Remove()
        {
            var result = _testHelper.ExecuteScript("var dict = new Dictionary<string, int>(); dict[\"a\"] = 1; dict.Remove(\"a\"); dict.Count;");
            Assert.AreEqual(0, result);
        }

        [Test]
        public void Executor_Reflection_DictionaryMethod_Keys()
        {
            var result = _testHelper.ExecuteScript("var dict = new Dictionary<string, int>(); dict[\"a\"] = 1; dict[\"b\"] = 2; dict.Keys.Count;");
            Assert.AreEqual(2, result);
        }

        [Test]
        public void Executor_Reflection_DictionaryMethod_Values()
        {
            // 测试 Dictionary.Values 集合
            var result = _testHelper.ExecuteScript("var dict = new Dictionary<string, int>(); dict[\"a\"] = 1; dict[\"b\"] = 2; dict.Values.Count;");
            Assert.AreEqual(2, result);
        }

        [Test]
        public void Executor_Reflection_Dictionary_IntKey_Assignment()
        {
            // 测试 int 类型 key 的字典赋值（修复后的功能）
            var result = _testHelper.ExecuteScript("var dict = new Dictionary<int, string>(); dict[1] = \"a\"; dict[2] = \"b\"; dict.Count;");
            Assert.AreEqual(2, result);
        }

        [Test]
        public void Executor_Reflection_ArrayMethod_GetLength()
        {
            // 数组创建语法不支持 new int[5]，改用数组初始化
            var result = _testHelper.ExecuteScript("var arr = new int[] { 1, 2, 3, 4, 5 }; arr.Length;");
            Assert.AreEqual(5, result);
        }

        [Test]
        public void Executor_Reflection_StaticMethod_Math()
        {
            // 静态方法通过反射调用
            var result = _testHelper.ExecuteScript("Math.Max(10, 20);");
            Assert.AreEqual(20, result);
        }

        [Test]
        public void Executor_Reflection_StaticMethod_Math_Abs()
        {
            var result = _testHelper.ExecuteScript("Math.Abs(-5);");
            Assert.AreEqual(5, result);
        }

        [Test]
        public void Executor_Reflection_StaticMethod_String_Format()
        {
            var result = _testHelper.ExecuteScript("string.Format(\"Hello {0}\", \"World\");");
            Assert.AreEqual("Hello World", result);
        }

        [Test]
        public void Executor_Reflection_StaticMethod_String_Concat()
        {
            var result = _testHelper.ExecuteScript("string.Concat(\"a\", \"b\");");
            Assert.AreEqual("ab", result);
        }

        [Test]
        public void Executor_Reflection_MethodChaining()
        {
            // 方法链式调用
            var result = _testHelper.ExecuteScript("\"  hello world  \".Trim().ToUpper().Substring(0, 5);");
            Assert.AreEqual("HELLO", result);
        }

        [Test]
        public void Executor_Reflection_ConvertMethod_ToString()
        {
            var result = _testHelper.ExecuteScript("Convert.ToString(123);");
            Assert.AreEqual("123", result);
        }

        [Test]
        public void Executor_Reflection_ConvertMethod_ToInt32()
        {
            var result = _testHelper.ExecuteScript("Convert.ToInt32(\"42\");");
            Assert.AreEqual(42, result);
        }

        #endregion

        #region LLM-Friendly GetComponent Syntax Tests

        /// <summary>
        /// 测试 LLM 常见的非标准 GetComponent 语法
        /// 支持: GetComponent("TypeName") 和 GetComponent(TypeName)
        /// </summary>

        [Test]
        public void Executor_GetComponent_StringArgument_ShortName()
        {
            // GetComponent("Rigidbody") - 字符串参数，简短类型名
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<Rigidbody>();
go.GetComponent(""Rigidbody"");
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Rigidbody>(result);
        }

        [Test]
        public void Executor_GetComponent_StringArgument_FullName()
        {
            // GetComponent("UnityEngine.Rigidbody") - 字符串参数，完全限定名
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<Rigidbody>();
go.GetComponent(""UnityEngine.Rigidbody"");
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Rigidbody>(result);
        }

        [Test]
        public void Executor_GetComponent_TypeIdentifier_ShortName()
        {
            // GetComponent(Rigidbody) - 类型标识符参数
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<Rigidbody>();
go.GetComponent(Rigidbody);
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Rigidbody>(result);
        }

        [Test]
        public void Executor_GetComponent_TypeIdentifier_FullName()
        {
            // GetComponent(UnityEngine.Rigidbody) - 完全限定类型标识符
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<Rigidbody>();
go.GetComponent(UnityEngine.Rigidbody);
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Rigidbody>(result);
        }

        [Test]
        public void Executor_AddComponent_StringArgument_ShortName()
        {
            // AddComponent("Rigidbody") - 字符串参数
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent(""Rigidbody"");
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Rigidbody>(result);
        }

        [Test]
        public void Executor_AddComponent_StringArgument_FullName()
        {
            // AddComponent("UnityEngine.BoxCollider") - 完全限定名字符串
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent(""UnityEngine.BoxCollider"");
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.BoxCollider>(result);
        }

        [Test]
        public void Executor_AddComponent_TypeIdentifier_ShortName()
        {
            // AddComponent(BoxCollider) - 类型标识符参数
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent(BoxCollider);
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.BoxCollider>(result);
        }

        [Test]
        public void Executor_GetComponentInChildren_StringArgument()
        {
            // GetComponentInChildren("Rigidbody") - 字符串参数
            var result = _testHelper.ExecuteScript(@"
var parent = new GameObject(""Parent"");
var child = new GameObject(""Child"");
child.transform.parent = parent.transform;
child.AddComponent<Rigidbody>();
parent.GetComponentInChildren(""Rigidbody"");
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Rigidbody>(result);
        }

        [Test]
        public void Executor_GetComponentInChildren_TypeIdentifier()
        {
            // GetComponentInChildren(Rigidbody) - 类型标识符参数
            var result = _testHelper.ExecuteScript(@"
var parent = new GameObject(""Parent"");
var child = new GameObject(""Child"");
child.transform.parent = parent.transform;
child.AddComponent<Rigidbody>();
parent.GetComponentInChildren(Rigidbody);
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Rigidbody>(result);
        }

        [Test]
        public void Executor_GetComponentInChildren_WithBoolArg_StringArgument()
        {
            // GetComponentInChildren("Rigidbody", true) - 字符串参数 + bool 参数
            var result = _testHelper.ExecuteScript(@"
var parent = new GameObject(""Parent"");
var child = new GameObject(""Child"");
child.transform.parent = parent.transform;
child.AddComponent<Rigidbody>();
child.SetActive(false);
parent.GetComponentInChildren(""Rigidbody"", true);
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Rigidbody>(result);
        }

        [Test]
        public void Executor_GetComponentInChildren_WithBoolArg_TypeIdentifier()
        {
            // GetComponentInChildren(Rigidbody, true) - 类型标识符 + bool 参数
            var result = _testHelper.ExecuteScript(@"
var parent = new GameObject(""Parent"");
var child = new GameObject(""Child"");
child.transform.parent = parent.transform;
child.AddComponent<Rigidbody>();
child.SetActive(false);
parent.GetComponentInChildren(Rigidbody, true);
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Rigidbody>(result);
        }

        [Test]
        public void Executor_GetComponents_StringArgument()
        {
            // GetComponents("Rigidbody") - 字符串参数
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<Rigidbody>();
go.GetComponents(""Rigidbody"");
");
            Assert.IsNotNull(result);
            var array = result as UnityEngine.Component[];
            Assert.IsNotNull(array);
            Assert.AreEqual(1, array.Length);
        }

        [Test]
        public void Executor_GetComponents_TypeIdentifier()
        {
            // GetComponents(Rigidbody) - 类型标识符参数
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<Rigidbody>();
go.GetComponents(Rigidbody);
");
            Assert.IsNotNull(result);
            var array = result as UnityEngine.Component[];
            Assert.IsNotNull(array);
            Assert.AreEqual(1, array.Length);
        }

        [Test]
        public void Executor_Component_GetComponent_StringArgument()
        {
            // 从 Component 调用 GetComponent("Transform")
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var transform = go.transform;
transform.GetComponent(""Transform"");
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Transform>(result);
        }

        [Test]
        public void Executor_Component_GetComponent_TypeIdentifier()
        {
            // 从 Component 调用 GetComponent(Transform)
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
var transform = go.transform;
transform.GetComponent(Transform);
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Transform>(result);
        }

        [Test]
        public void Executor_GetComponent_GenericSyntax_StillWorks()
        {
            // 确保标准泛型语法仍然工作
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<Rigidbody>();
go.GetComponent<Rigidbody>();
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<UnityEngine.Rigidbody>(result);
        }

        #endregion

        #region Custom Type GetComponent Tests

        [Test]
        public void Executor_GetComponent_CustomType_StringArgument()
        {
            // 使用自定义类型名的字符串参数（完全限定类型名）
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<UnityUse.Test.Dummies.DummyMonoBehaviour>();
go.GetComponent(""UnityUse.Test.Dummies.DummyMonoBehaviour"");
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<Dummies.DummyMonoBehaviour>(result);
        }

        [Test]
        public void Executor_GetComponent_CustomType_TypeIdentifier()
        {
            // 使用自定义类型标识符（完全限定类型名）
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<UnityUse.Test.Dummies.DummyMonoBehaviour>();
go.GetComponent(UnityUse.Test.Dummies.DummyMonoBehaviour);
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<Dummies.DummyMonoBehaviour>(result);
        }

        [Test]
        public void Executor_GetComponent_CustomType_FullyQualifiedName()
        {
            // 使用完全限定类型名
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<UnityUse.Test.Dummies.DummyMonoBehaviour>();
go.GetComponent(""UnityUse.Test.Dummies.DummyMonoBehaviour"");
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<Dummies.DummyMonoBehaviour>(result);
        }

        [Test]
        public void Executor_GetComponent_InterfaceType_StringArgument()
        {
            // 使用接口类型名的字符串参数（完全限定类型名）
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<UnityUse.Test.Dummies.DummyMonoBehaviour>();
go.GetComponent(""UnityUse.Test.Dummies.DummyInterface"");
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<Dummies.DummyInterface>(result);
        }

        [Test]
        public void Executor_GetComponent_InterfaceType_TypeIdentifier()
        {
            // 使用接口类型标识符（完全限定类型名）
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent<UnityUse.Test.Dummies.DummyMonoBehaviour>();
go.GetComponent(UnityUse.Test.Dummies.DummyInterface);
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<Dummies.DummyInterface>(result);
        }

        [Test]
        public void Executor_AddComponent_CustomType_StringArgument()
        {
            // 使用字符串参数添加自定义组件（完全限定类型名）
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent(""UnityUse.Test.Dummies.DummyMonoBehaviour"");
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<Dummies.DummyMonoBehaviour>(result);
        }

        [Test]
        public void Executor_AddComponent_CustomType_TypeIdentifier()
        {
            // 使用类型标识符添加自定义组件（完全限定类型名）
            var result = _testHelper.ExecuteScript(@"
var go = new GameObject(""Test"");
go.AddComponent(UnityUse.Test.Dummies.DummyMonoBehaviour);
");
            Assert.IsNotNull(result);
            Assert.IsInstanceOf<Dummies.DummyMonoBehaviour>(result);
        }

        #endregion

        #region go.Find Redirect + English Special-Case Errors (2026-10-24)

        [Test]
        public void GameObject_InstanceFind_Removed_RedirectsToTransformFind()
        {
            // GameObject 没有实例 Find（2026-10-24 移除吸收特例）：幻觉调用得到定向指路错误，
            // 不再静默猜测返回类型（原特例返回 GameObject，类比 transform.Find 的链在返回类型处断裂）
            var probe = new UnityEngine.GameObject("findredirect_probe");
            try
            {
                var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                    "var p = GameObject.Find(\"findredirect_probe\"); p.Find(\"Child\");"));
                StringAssert.Contains("GameObject has no instance method 'Find'", ex!.Message);
                StringAssert.Contains("go.transform.Find(name)", ex!.Message);
                StringAssert.Contains("GameObject.Find(name)", ex!.Message);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probe);
            }
        }

        [Test]
        public void GameObject_SpecialCaseErrors_AreEnglish()
        {
            // 特例报错文案统一英文（2026-10-24 locale 事故预防：中文文案在其他 locale 下乱码/不可读）
            var probe = new UnityEngine.GameObject("engmsg_probe");
            try
            {
                var ex1 = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                    "var p = GameObject.Find(\"engmsg_probe\"); p.SetActive(1);"));
                StringAssert.Contains("SetActive: argument type mismatch", ex1!.Message);

                var ex2 = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                    "var p = GameObject.Find(\"engmsg_probe\"); p.SendMessage();"));
                StringAssert.Contains("SendMessage: missing argument", ex2!.Message);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probe);
            }
        }

        #endregion
    }
}
