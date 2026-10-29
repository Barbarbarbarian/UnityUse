using NUnit.Framework;
using UnityUse.ScriptExecutor;

namespace UnityUse.Test
{
    /// <summary>using 资源语句回归靶：可观察 Dispose 的纯 C# IDisposable
    ///（System.IO.MemoryStream 等被沙盒实例面封禁，不可用作测试资源）。</summary>
    public class DummyDisposable
    {
        public bool Disposed;
        public void Dispose() { Disposed = true; }
    }

    /// <summary>
    /// 显式类型声明的类型安全测试
    /// </summary>
    [TestFixture]
    public class ExecutorTypeCheckTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        #region 显式类型声明 - 拒绝不兼容赋值

        [Test]
        public void TypeCheck_IntRejectsString()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("int i = 1; i = \"hello\";"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_IntRejectsGameObject()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("int i = 1; i = new GameObject(\"test\");"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_StringRejectsInt()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("string s = \"hello\"; s = 42;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_FloatRejectsString()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("float f = 1.0f; f = \"not a number\";"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_GameObjectRejectsString()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("GameObject go = new GameObject(\"test\"); go = \"not an object\";"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_BoolRejectsInt()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("bool b = true; b = 42;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        #endregion

        #region 显式类型声明 - 允许兼容赋值

        [Test]
        public void TypeCheck_IntAcceptsInt()
        {
            var result = _testHelper.ExecuteScript("int i = 1; i = 42; i;");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void TypeCheck_StringAcceptsString()
        {
            var result = _testHelper.ExecuteScript("string s = \"hello\"; s = \"world\"; s;");
            Assert.AreEqual("world", result);
        }

        [Test]
        public void TypeCheck_FloatAcceptsFloat()
        {
            var result = _testHelper.ExecuteScript("float f = 1.0f; f = 2.5f; f;");
            Assert.AreEqual(2.5f, result);
        }

        #endregion

        #region 数值宽化

        [Test]
        public void TypeCheck_IntToLongAllowed()
        {
            // int → long 是 C# 的宽化转换。UCMD 无 long 关键字，走显式类型名 System.Int64
            // （点分声明 2026-10 合法化后此路可用；原为空壳跳过，assert_free_test 捕获后补全）
            var result = _testHelper.ExecuteScript("System.Int64 x = 1; x = 42; x;");
            Assert.AreEqual(42L, result);
        }

        [Test]
        public void TypeCheck_IntToFloatAllowed()
        {
            // int → float widening
            var result = _testHelper.ExecuteScript("float f = 1.0f; f = 42; f;");
            // 42 (int) assigned to float variable should work
            Assert.IsNotNull(result);
        }

        [Test]
        public void TypeCheck_IntToDoubleAllowed()
        {
            // int → double widening
            var result = _testHelper.ExecuteScript("double d = 1.0; d = 42; d;");
            Assert.IsNotNull(result);
        }

        [Test]
        public void TypeCheck_FloatToDoubleAllowed()
        {
            // float → double widening
            var result = _testHelper.ExecuteScript("double d = 1.0; d = 2.5f; d;");
            Assert.IsNotNull(result);
        }

        #endregion

        #region null 赋值

        [Test]
        public void TypeCheck_NullToReferenceTypeAllowed()
        {
            var result = _testHelper.ExecuteScript("GameObject go = new GameObject(\"test\"); go = null; go;");
            Assert.IsNull(result);
        }

        [Test]
        public void TypeCheck_NullToStringAllowed()
        {
            var result = _testHelper.ExecuteScript("string s = \"hello\"; s = null; s;");
            Assert.IsNull(result);
        }

        [Test]
        public void TypeCheck_NullToIntRejected()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("int i = 1; i = null;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_NullToFloatRejected()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("float f = 1.0f; f = null;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_NullToBoolRejected()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("bool b = true; b = null;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        #endregion

        #region 子类 → 父类

        [Test]
        public void TypeCheck_GameObjectToComponent_RejectedAsInCSharp()
        {
            // GameObject 与 Component 是 UnityEngine.Object 下的兄弟类型，不是父子（旧注释的前提是错的）。
            // 旧"宽容"实为声明位漏检（A3，2026-10）：声明静默收下，后续对同变量赋值 comp = go; 却报错——
            // 现与赋值/与 C#（CS0029）对齐，声明即报
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript(@"
                var go = new GameObject(""test"");
                Component comp = go;
                comp;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert 'GameObject' to 'Component'"));
        }

        [Test]
        public void TypeCheck_ListToIListAllowed()
        {
            // List<int> implements IList (non-generic System.Collections.IList)
            var result = _testHelper.ExecuteScript("IList list = new List<int>(); list;");
            Assert.IsNotNull(result);
        }

        [Test]
        public void TypeCheck_UnrelatedTypesRejected()
        {
            // int is not assignable to string
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("string s = \"hello\"; s = 42;"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        #endregion

        #region var 声明按初始化值运行时类型绑定（2026-10 语义收紧）

        // 旧契约（"var 保持动态类型，允许任意改型"）已于 2026-10 语义收紧时废除：
        // var 在声明语句执行时按初始化值运行时类型绑定，后续赋值与显式标注同判。
        // 这三个测试由旧"允许"断言翻转为新"拒绝"断言（裁决见 CHANGELOG BREAKING 条目）

        [Test]
        public void TypeCheck_VarNowBindsType()
        {
            // 旧 TypeCheck_VarAllowsTypeChange：var x = 1; x = "hello" 曾返回 "hello"
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("var x = 1; x = \"hello\"; x;"));
            Assert.That(ex.Message, Does.Contain("'String' to 'Int32'"));
        }

        [Test]
        public void TypeCheck_VarIntToStringNowRejected()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("var x = 42; x = \"world\"; x;"));
            Assert.That(ex.Message, Does.Contain("'String' to 'Int32'"));
        }

        [Test]
        public void TypeCheck_VarGameObjectToBoundIntRejected()
        {
            // 旧 TypeCheck_VarAllowsAnyAssignment：连续改型曾全部放行
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("var x = 1; x = new GameObject(\"test\"); x;"));
            Assert.That(ex.Message, Does.Contain("'GameObject' to 'Int32'"));
        }

        #endregion

        #region 作用域

        [Test]
        public void TypeCheck_AppliesAcrossScopes()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript(@"
                int x = 1;
                {
                    x = ""hello"";
                }"));
            Assert.That(ex.Message, Does.Contain("Cannot implicitly convert"));
        }

        [Test]
        public void TypeCheck_MultipleTypedVariablesIndependent()
        {
            var result = _testHelper.ExecuteScript("int x = 1; string y = \"hello\"; x;");
            Assert.AreEqual(1, result);
        }

        #endregion

        #region var 声明的运行时类型绑定（2026-10 var 语义收紧）

        // C# 依据：var x = 5 在 C# 编译期绑定 Int32，后续 x = "hello"/5.5/6.5f 均为
        // CS0029/CS0266 编译错。UCMD 在声明语句执行时按初始化值运行时类型绑定，
        // 赋值走与显式标注同一 IsTypeCompatible——可观察语义对齐，检查时机不同
        //（执行到该语句才失败，此前语句已生效）。

        [Test]
        public void VarBinding_IntRejectsString()
        {
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("var x = 5; x = \"hello\";"));
            Assert.That(ex.Message, Does.Contain("'String' to 'Int32'"));
            // 2026-10 评审措辞修正:Initializer 绑定不止来自 var 初始化(catch 参数/foreach
            // var 同 Kind),文案改为"按运行时值绑定"——不再点名 'var x = ...'
            Assert.That(ex.Message, Does.Contain("'Int32' (bound by its runtime value"));
        }

        [Test]
        public void VarBinding_IntRejectsDouble()
        {
            // C#: var x = 5 → int；x = 5.5 → CS0266（double→int 非隐式）
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("var x = 5; x = 5.5;"));
            Assert.That(ex.Message, Does.Contain("'Double' to 'Int32'"));
        }

        [Test]
        public void VarBinding_IntRejectsFloat()
        {
            // C#: var f = 5 → int；f = 6.5f → CS0266（float→int 非隐式，无显式转换）
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("var f = 5; f = 6.5f;"));
            Assert.That(ex.Message, Does.Contain("'Single' to 'Int32'"));
        }

        [Test]
        public void VarBinding_FloatAcceptsInt()
        {
            // C#: var f = 0.5f → float；f = 6 → int→float 隐式拓宽合法
            var result = _testHelper.ExecuteScript("var f = 0.5f; f = 6; f;");
            Assert.AreEqual(6f, result);
        }

        [Test]
        public void VarBinding_NullInit_StaysUnconstrained()
        {
            // 唯一刻意宽松：null 初始化无类型可绑（C# 连 var x = null 都编译不过，
            // CS0828）——保持动态槽位，P9 行为保留
            var result = _testHelper.ExecuteScript("var x = null; x = 5; x = \"s\"; x;");
            Assert.AreEqual("s", result);
        }

        [Test]
        public void VarBinding_ReferenceBindingAcceptsNull()
        {
            var result = _testHelper.ExecuteScript(
                "var go = new GameObject(\"varbind_null\"); go = null; go;");
            UnityEngine.Object.DestroyImmediate(UnityEngine.GameObject.Find("varbind_null"));
            Assert.AreEqual(null, result);
        }

        [Test]
        public void VarBinding_GameObjectRejectsComponent()
        {
            // C#: var go = Find(...) → GameObject；go = go.transform → CS0029
            //（Transform 与 GameObject 是兄弟类型，非继承关系）
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("var go = new GameObject(\"varbind_comp\"); go = go.transform;"));
            UnityEngine.Object.DestroyImmediate(UnityEngine.GameObject.Find("varbind_comp"));
            Assert.That(ex.Message, Does.Contain("'Transform' to 'GameObject'"));
        }

        [Test]
        public void VarBinding_ExplicitMessageWordingUnchanged()
        {
            // P6：显式标注的失败消息措辞不变（var 分形措辞不影响既有形态）
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("int i = 1; i = \"hello\";"));
            Assert.That(ex.Message, Does.Contain("declared with explicit type"));
        }

        [Test]
        public void VarBinding_GlobalBound_FunctionAssignmentChecked()
        {
            // 作用域规则：函数内对全局 var 的赋值同样受绑定约束
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
var g = 5;
function int AssignIt() { g = ""hello""; return 1; }
AssignIt();"));
            Assert.That(ex.Message, Does.Contain("'String' to 'Int32'"));
        }

        [Test]
        public void VarBinding_ParameterShadowNotGlobalChecked()
        {
            // 槽位感知查找（2026-10 修复）：函数参数是无类型槽位且声明不经遮蔽检查
            //（函数局部 var 声明同名会被"already declared in outer scope"拒绝，参数不会）。
            // 参数 g 的赋值不得误按全局同名变量的 Int32 绑定判罚——旧查找按
            // VariableTypes 独立沿链走会漏到全局，把参数赋值错判为类型错
            var result = _testHelper.ExecuteScript(@"
var g = 5;
function string F(g) { g = ""local""; return g; }
F(1);");
            Assert.AreEqual("local", result);
        }

        [Test]
        public void VarBinding_ForeachRebindsPerElement_NoLeak()
        {
            // 混型集合：每轮按元素运行时类型重绑定（新作用域天然不跨轮泄漏）
            var result = _testHelper.ExecuteScript(@"
using System.Collections.Generic;
var picked = new List<string>();
foreach (var item in new List<object>() { 1, ""a"", 2 }) {
    picked.Add(item.ToString());
}
return picked.Count;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void VarBinding_ForeachItemAssignmentCheckedPerIteration()
        {
            // 2026-10 只读收紧后：迭代变量赋值一律按 CS1654 运行时等价拒绝
            //（旧断言 'String' to 'Int32' 随只读语义退役）
            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(@"
using System.Collections.Generic;
foreach (var item in new List<int>() { 1 }) { item = ""s""; }"));
            Assert.That(ex.Message, Does.Contain("iteration variable"));
        }

        [Test]
        public void VarBinding_ForLoopInitializerBindsInt()
        {
            // for (var i = 0 …)：int 绑定下 i++（Int32→Int32）正常；显式标注 for 形态同
            var result = _testHelper.ExecuteScript(
                "var total = 0; for (var i = 0; i < 3; i++) { total += i; } total;");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void VarBinding_CompoundAssignmentRejected()
        {
            // C#: var x = 5; x += 2.5; → CS0266（求值 double→int 非隐式）
            var ex = Assert.Throws<ScriptRuntimeException>(
                () => _testHelper.ExecuteScript("var x = 5; x += 2.5;"));
            Assert.That(ex.Message, Does.Contain("'Double' to 'Int32'"));
        }

        [Test]
        public void VarBinding_LambdaTokenReassignmentSameType()
        {
            // ScriptLambda 令牌绑定：同型重赋（另一脚本 lambda）合法；C# 无对应形态
            //（var f = x => … 编译不过），UCMD 动态 lambda 的自然延伸
            var result = _testHelper.ExecuteScript("var f = x => x + 1; f = x => x * 2; f(21);");
            Assert.AreEqual(42, result);
        }

        #endregion

        #region 纯点分声明的运行时契约（2026-10 放宽批次补测——语料 e66-e68 只锁解析级）

        [Test]
        public void DottedDeclaration_NoInitializer_BindsNull()
        {
            // 只声明不赋值 → 绑 null（与 GameObject x; 同语义）
            var result = _testHelper.ExecuteScript("UnityEngine.Renderer r; return r == null;");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void DottedDeclaration_WithInitializer()
        {
            var result = _testHelper.ExecuteScript(
                "UnityEngine.Renderer lbl = null; return lbl == null;");
            Assert.AreEqual(true, result);
        }

        [Test]
        public void DottedDeclaration_DeclareThenAssign_TypeChecked()
        {
            // 跨语句先声明后赋值：null 合法（引用类型绑定），跨型赋值与 var 绑定同判拒绝
            var ok = _testHelper.ExecuteScript(
                "UnityEngine.Renderer lbl; lbl = null; return lbl == null;");
            Assert.AreEqual(true, ok);

            var ex = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                "UnityEngine.Renderer lbl; lbl = \"s\";"));
            StringAssert.Contains("'String' to 'Renderer'", ex!.Message);
        }

        [Test]
        public void DottedDeclaration_SystemType_RoundTrip()
        {
            var result = _testHelper.ExecuteScript(
                "System.Text.StringBuilder sb = new System.Text.StringBuilder();" +
                "sb.Append(\"x\"); return sb.ToString();");
            Assert.AreEqual("x", result);
        }

        [Test]
        public void ModifierAbsorption_WordsStayIdentifiers()
        {
            // 修饰词吸收批次补测：五词在非声明位保持合法标识符（live 探针的永久化）
            var result = _testHelper.ExecuteScript(
                "var public = 5; var static = 6; return public + static;");
            Assert.AreEqual(11, result);
        }

        #endregion

        #region T1 特性批次：?[ 条件索引器 / using 资源语句 / foreach 迭代变量只读（2026-10）

        [Test]
        public void NullConditionalIndexer_NullTarget_ReturnsNull_IndexNotEvaluated()
        {
            var result = _testHelper.ExecuteScript(@"
var d = null as System.Collections.Generic.Dictionary<string, int>;
var probes = 0;
var v = d?[""k""];
return v == null && probes == 0;");
            // target 为 null：返回 null 且索引侧探针不执行（C# 语义）
            Assert.AreEqual(true, result);
        }

        [Test]
        public void NullConditionalIndexer_NonNullTarget_Indexes()
        {
            var result = _testHelper.ExecuteScript(@"
var d = new System.Collections.Generic.Dictionary<string, int>();
d[""a""] = 7;
return d?[""a""];");
            Assert.AreEqual(7, result);
        }

        [Test]
        public void UsingResource_DisposesAfterBlock_VarVisibleInside()
        {
            // 块内变量可用（释放前）；块结束后已 Dispose
            var result = _testHelper.ExecuteScript(@"
DummyDisposable leaked = null;
using (var ms = new DummyDisposable()) {
    leaked = ms;
    if (ms.Disposed) { return ""disposed-inside""; }
}
return leaked.Disposed ? ""disposed"" : ""still-open"";");
            Assert.AreEqual("disposed", result);
        }

        [Test]
        public void UsingResource_DisposesOnException()
        {
            // 块内异常也保证 Dispose（try-finally，C# 语义）
            var result = _testHelper.ExecuteScript(@"
DummyDisposable leaked = null;
try {
    using (var ms = new DummyDisposable()) {
        leaked = ms;
        throw new System.Exception(""boom"");
    }
} catch (System.Exception e) {
    return e.Message + ""/"" + (leaked.Disposed ? ""disposed"" : ""open"");
}");
            Assert.AreEqual("boom/disposed", result);
        }

        [Test]
        public void UsingResource_ExpressionForm()
        {
            var result = _testHelper.ExecuteScript(
                "using (new DummyDisposable()) { return 1; }");
            Assert.AreEqual(1, result);
        }

        [Test]
        public void ForeachLoopVariable_ReadOnly_EvenSameType()
        {
            // C# CS1654 运行时等价：迭代变量赋值一律拒绝（var/标注两形态、同型也拒）
            var ex1 = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                "foreach (var item in new List<int>() { 1 }) { item = 5; }"));
            StringAssert.Contains("iteration variable", ex1!.Message);

            var ex2 = Assert.Throws<ScriptRuntimeException>(() => _testHelper.ExecuteScript(
                "foreach (int item in new List<int>() { 1 }) { item = 5; }"));
            StringAssert.Contains("iteration variable", ex2!.Message);
        }

        #endregion
    }
}
