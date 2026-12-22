using System;
using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.Test
{
    /// <summary>
    /// 函数定义和调用测试
    /// </summary>
    [TestFixture]
    public class ExecutorFunctionTests
    {
        private readonly TestHelper _testHelper = new TestHelper();

        /// <summary>ANTLR 解析并断言无错（旧手写解析器 2026-08 移除，结构断言保留）。</summary>
        private static Program ParseOk(string source)
        {
            var (program, errors) = UnityUse.ScriptExecutor.Antlr.AntlrDriver.Parse(source);
            Assert.AreEqual(0, errors.Count, "parse errors: " + (errors.Count > 0 ? errors[0].ToString() : ""));
            return program!;
        }

        #region Parser Tests

        [Test]
        public void Parser_Parses_Void_Function_NoParams()
        {
            var program = ParseOk("void Greet() { }");

            Assert.AreEqual(1, program.Statements.Count);
            var func = program.Statements[0] as FunctionDeclaration;
            Assert.IsNotNull(func);
            Assert.AreEqual("void", func.ReturnTypeName);
            Assert.AreEqual("Greet", func.Name);
            Assert.AreEqual(0, func.Parameters.Count);
            Assert.IsNotNull(func.Body);
        }

        [Test]
        public void Parser_Parses_Void_Function_UntypedParams()
        {
            var program = ParseOk("void Create(name, x, y, z) { }");

            var func = program.Statements[0] as FunctionDeclaration;
            Assert.IsNotNull(func);
            Assert.AreEqual("Create", func.Name);
            Assert.AreEqual(4, func.Parameters.Count);
            Assert.AreEqual("name", func.Parameters[0].Name);
            Assert.IsNull(func.Parameters[0].TypeName);
            Assert.AreEqual("z", func.Parameters[3].Name);
            Assert.IsNull(func.Parameters[3].TypeName);
        }

        [Test]
        public void Parser_Parses_Function_Keyword_Style()
        {
            var program = ParseOk("function Add(a, b) { return a + b; }");

            var func = program.Statements[0] as FunctionDeclaration;
            Assert.IsNotNull(func);
            Assert.AreEqual("function", func.ReturnTypeName);
            Assert.AreEqual("Add", func.Name);
            Assert.AreEqual(2, func.Parameters.Count);
        }

        [Test]
        public void Parser_Parses_TypedReturn_Function_TypedParams()
        {
            var program = ParseOk("int Add(int a, int b) { return a + b; }");

            var func = program.Statements[0] as FunctionDeclaration;
            Assert.IsNotNull(func);
            Assert.AreEqual("int", func.ReturnTypeName);
            Assert.AreEqual("Add", func.Name);
            Assert.AreEqual(2, func.Parameters.Count);
            Assert.AreEqual("int", func.Parameters[0].TypeName);
            Assert.AreEqual("a", func.Parameters[0].Name);
            Assert.AreEqual("int", func.Parameters[1].TypeName);
            Assert.AreEqual("b", func.Parameters[1].Name);
        }

        [Test]
        public void Parser_Parses_Function_WithIdentifierTypeParams()
        {
            var program = ParseOk("void Setup(GameObject obj, Transform t) { }");

            var func = program.Statements[0] as FunctionDeclaration;
            Assert.IsNotNull(func);
            Assert.AreEqual(2, func.Parameters.Count);
            Assert.AreEqual("GameObject", func.Parameters[0].TypeName);
            Assert.AreEqual("obj", func.Parameters[0].Name);
            Assert.AreEqual("Transform", func.Parameters[1].TypeName);
            Assert.AreEqual("t", func.Parameters[1].Name);
        }

        [Test]
        public void Parser_Parses_Function_WithGenericTypedParam()
        {
            var program = ParseOk("void Process(List<string> items) { }");

            var func = program.Statements[0] as FunctionDeclaration;
            Assert.IsNotNull(func);
            Assert.AreEqual(1, func.Parameters.Count);
            Assert.AreEqual("List<string>", func.Parameters[0].TypeName);
            Assert.AreEqual("items", func.Parameters[0].Name);
        }

        [Test]
        public void Parser_Parses_Function_WithBody()
        {
            var source = @"void CreateCube(name) {
    var go = new GameObject(name);
    go.transform.position = new Vector3(0, 1, 0);
}";
            var program = ParseOk(source);

            var func = program.Statements[0] as FunctionDeclaration;
            Assert.IsNotNull(func);
            Assert.AreEqual(2, func.Body.Statements.Count);
            Assert.IsInstanceOf<VarDeclaration>(func.Body.Statements[0]);
            Assert.IsInstanceOf<ExpressionStatement>(func.Body.Statements[1]);
        }

        [Test]
        public void Parser_Parses_Function_NotConfusedWithTypeDeclaration()
        {
            // GameObject go = null; 不应被识别为函数声明
            var program = ParseOk("GameObject go = null;");

            Assert.AreEqual(1, program.Statements.Count);
            Assert.IsInstanceOf<VarDeclaration>(program.Statements[0]);
            var varDecl = program.Statements[0] as VarDeclaration;
            Assert.AreEqual("GameObject", varDecl.TypeName);
            Assert.AreEqual("go", varDecl.Name);
        }

        [Test]
        public void Parser_Parses_Function_NotConfusedWithMethodCall()
        {
            // Button(obj) 应被解析为方法调用，不是函数声明
            var program = ParseOk("Button(obj);");

            Assert.AreEqual(1, program.Statements.Count);
            Assert.IsInstanceOf<ExpressionStatement>(program.Statements[0]);
        }

        [Test]
        public void Parser_Parses_Function_WithKeywordTypeParams()
        {
            var program = ParseOk("void Init(string name, float x, bool active) { }");

            var func = program.Statements[0] as FunctionDeclaration;
            Assert.IsNotNull(func);
            Assert.AreEqual(3, func.Parameters.Count);
            Assert.AreEqual("string", func.Parameters[0].TypeName);
            Assert.AreEqual("float", func.Parameters[1].TypeName);
            Assert.AreEqual("bool", func.Parameters[2].TypeName);
        }

        #endregion

        #region Basic Execution Tests

        [Test]
        public void Function_Void_NoParams_ExecutesBody()
        {
            var result = _testHelper.ExecuteScript(@"
var x = 0;
void SetX() { x = 42; }
SetX();
x;
");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void Function_Void_WithUntypedParams_ExecutesBody()
        {
            var result = _testHelper.ExecuteScript(@"
var result = """";
void Greet(name) { result = ""Hello "" + name; }
Greet(""World"");
result;
");
            Assert.AreEqual("Hello World", result);
        }

        [Test]
        public void Function_ReturnsValue()
        {
            var result = _testHelper.ExecuteScript(@"
int Add(a, b) { return a + b; }
Add(3, 4);
");
            Assert.AreEqual(7, result);
        }

        [Test]
        public void Function_WithTypedParams_ReturnsValue()
        {
            var result = _testHelper.ExecuteScript(@"
int Add(int a, int b) { return a + b; }
Add(10, 20);
");
            Assert.AreEqual(30, result);
        }

        [Test]
        public void Function_FunctionKeyword_ReturnsValue()
        {
            var result = _testHelper.ExecuteScript(@"
function Multiply(a, b) { return a * b; }
Multiply(6, 7);
");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void Function_ResultStoredInVariable()
        {
            var result = _testHelper.ExecuteScript(@"
int Square(x) { return x * x; }
var s = Square(5);
s;
");
            Assert.AreEqual(25, result);
        }

        [Test]
        public void Function_Void_ReturnsNull()
        {
            var result = _testHelper.ExecuteScript(@"
void Noop() {}
var r = Noop();
r;
");
            Assert.IsNull(result);
        }

        #endregion

        #region Forward Reference Tests

        [Test]
        public void Function_ForwardReference_Works()
        {
            // 函数定义在调用之后，仍可正常工作（前向引用）
            var result = _testHelper.ExecuteScript(@"
var r = Double(21);
int Double(x) { return x * 2; }
r;
");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void Function_MutualRecursion_NotTested()
        {
            // 两个函数互相调用（前向引用）
            var result = _testHelper.ExecuteScript(@"
bool IsEven(n) { if (n == 0) return true; return IsOdd(n - 1); }
bool IsOdd(n) { if (n == 0) return false; return IsEven(n - 1); }
IsEven(4);
");
            Assert.AreEqual(true, result);
        }

        #endregion

        #region Recursion Tests

        [Test]
        public void Function_Recursion_Fibonacci()
        {
            var result = _testHelper.ExecuteScript(@"
int Fib(n) {
    if (n <= 1) return n;
    return Fib(n - 1) + Fib(n - 2);
}
Fib(10);
");
            Assert.AreEqual(55, result);
        }

        [Test]
        public void Function_Recursion_Factorial()
        {
            var result = _testHelper.ExecuteScript(@"
int Fact(n) {
    if (n <= 1) return 1;
    return n * Fact(n - 1);
}
Fact(6);
");
            Assert.AreEqual(720, result);
        }

        #endregion

        #region Scope Tests

        [Test]
        public void Function_ParamsAreLocalToScope()
        {
            // 函数参数不应污染外部作用域
            var result = _testHelper.ExecuteScript(@"
var x = 10;
void SetX(x) { x = 99; }
SetX(5);
x;
");
            Assert.AreEqual(10, result);
        }

        [Test]
        public void Function_LocalVarsAreLocalToScope()
        {
            var result = _testHelper.ExecuteScript(@"
var x = 10;
void Func() { var y = 99; }
Func();
x;
");
            Assert.AreEqual(10, result);
        }

        [Test]
        public void Function_CanReadOuterVariables()
        {
            // 函数体可以读取外部变量（非闭包语义，直接访问全局作用域）
            var result = _testHelper.ExecuteScript(@"
var multiplier = 3;
int Scale(x) { return x * multiplier; }
Scale(7);
");
            Assert.AreEqual(21, result);
        }

        [Test]
        public void Function_ParamShadowsOuterVariable()
        {
            var result = _testHelper.ExecuteScript(@"
var x = 100;
int GetX(x) { return x; }
GetX(42);
");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void Function_CallerAndCalleeCanShareLocalNames()
        {
            // agent 反馈 P1：调用链上的父子函数各声明同名局部变量（双方都有 total/i）曾报
            // "Variable 'i' is already declared in an outer scope"。函数作用域现在挂在全局
            // 作用域之上（隔离于调用者），同名局部变量互不冲突——与 C# 直觉一致。
            var result = _testHelper.ExecuteScript(@"
int Helper(n) {
    var total = 0;
    for (var i = 0; i < n; i++) { total = total + i; }
    return total;
}
int Main2(n) {
    var total = 0;
    for (var i = 0; i < n; i++) { total = total + Helper(i); }
    return total;
}
Main2(3);
");
            Assert.AreEqual(0 + 0 + 1, result);
        }

        [Test]
        public void Function_LocalShadowsTopLevelVariable_BothOrders_NoOrderDependentError()
        {
            // NU-122：函数局部与顶层变量同名。此前声明冲突检查逐层查到全局且在执行期
            // 求值——顶层变量声明"之前"的调用正常、"之后"的调用才抛 already declared
            //（顺序依赖 + 已执行副作用不回滚，atp2 现场留了 51 个物体）。现函数体是
            // 独立声明空间：同名合法，局部在函数内遮蔽顶层（C# 方法局部 vs 字段）
            var result = _testHelper.ExecuteScript(@"
function int F() { var n = 1; return n; }
var a = F();
var n = 5;
var b = F();
return ""a="" + a + "" b="" + b + "" n="" + n;
");
            Assert.AreEqual("a=1 b=1 n=5", result);
        }

        [Test]
        public void Function_LocalShadowsTopLevel_TypedDecl_ReadsInnermostFirst()
        {
            // 显式类型声明同口径 + 读取内层优先：函数内读写的是局部，顶层值不被触碰
            var result = _testHelper.ExecuteScript(@"
var path = ""global-path"";
function string Store() {
    var path = ""local-path"";
    return path;
}
var got = Store();
return got + ""|"" + path;
");
            Assert.AreEqual("local-path|global-path", result);
        }

        [Test]
        public void Function_BodyBlock_StillConflictsWithFunctionLocal()
        {
            // 声明空间收缩只发生在函数边界，不发生在函数内的块边界：嵌套块与函数体
            // 同一 C# 声明空间，同名仍报错（保持既有行为）
            var ex = Assert.Throws<UnityUse.ScriptExecutor.ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(@"
function int F() {
    var x = 1;
    if (true) { var x = 2; }
    return x;
}
F();
"));
            StringAssert.Contains("outer scope", ex!.Message);
        }

        [Test]
        public void TopLevelBlock_StillConflictsWithTopLevelVariable()
        {
            // 顶层块 vs 顶层变量：无函数边界介入，保持旧行为（不能隐藏）
            var ex = Assert.Throws<UnityUse.ScriptExecutor.ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(@"
var n = 5;
if (true) { var n = 1; }
"));
            StringAssert.Contains("outer scope", ex!.Message);
        }

        [Test]
        public void Function_CannotReadCallerLocals()
        {
            // 隔离语义的另一面：函数看不到调用者的局部变量（无动态作用域）。
            // 读全局变量仍然合法（见 Function_CanReadOuterVariables）。
            var ex = Assert.Throws<UnityUse.ScriptExecutor.ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(@"
int Outer() {
    var hidden = 7;
    return ReadHidden();
}
int ReadHidden() { return hidden; }
Outer();
"));
            StringAssert.Contains("hidden", ex!.Message);
        }

        #endregion

        #region Multiple Functions Tests

        [Test]
        public void Function_MultipleFunctions()
        {
            var result = _testHelper.ExecuteScript(@"
int Add(a, b) { return a + b; }
int Sub(a, b) { return a - b; }
var r1 = Add(10, 5);
var r2 = Sub(10, 5);
r1 + r2;
");
            Assert.AreEqual(20, result);
        }

        [Test]
        public void Function_OneFunctionCallsAnother()
        {
            var result = _testHelper.ExecuteScript(@"
int Double(x) { return x * 2; }
int DoubleAndAdd(a, b) { return Double(a) + Double(b); }
DoubleAndAdd(3, 4);
");
            Assert.AreEqual(14, result);
        }

        #endregion

        #region Error Cases

        [Test]
        public void Function_DuplicateDefinition_ThrowsError()
        {
            Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(@"
void Foo() {}
void Foo() {}
"));
        }

        [Test]
        public void Function_ArgumentCountMismatch_ThrowsError()
        {
            Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(@"
void Foo(x) {}
Foo(1, 2);
"));
        }

        [Test]
        public void Function_ArgumentCountMismatch_TooFew_ThrowsError()
        {
            Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(@"
void Foo(x, y) {}
Foo(1);
"));
        }

        [Test]
        public void Function_CallDepthExceeded_ThrowsError()
        {
            Assert.Throws<ScriptRuntimeException>(() =>
                _testHelper.ExecuteScript(@"
void Recurse() { Recurse(); }
Recurse();
"));
        }

        #endregion

        #region Return Statement Tests

        [Test]
        public void Function_ReturnInsideIf()
        {
            var result = _testHelper.ExecuteScript(@"
int Abs(x) {
    if (x < 0) return -x;
    return x;
}
Abs(-7);
");
            Assert.AreEqual(7, result);
        }

        [Test]
        public void Function_ReturnInsideLoop()
        {
            var result = _testHelper.ExecuteScript(@"
int Sum(n) {
    var total = 0;
    for (var i = 1; i <= n; i = i + 1) {
        total = total + i;
    }
    return total;
}
Sum(10);
");
            Assert.AreEqual(55, result);
        }

        [Test]
        public void Function_EarlyReturn()
        {
            var result = _testHelper.ExecuteScript(@"
int Early(a) {
    if (a > 0) return 100;
    return -1;
}
var r1 = Early(5);
var r2 = Early(-5);
r1 + r2;
");
            Assert.AreEqual(99, result);
        }

        [Test]
        public void Function_ReturnString()
        {
            var result = _testHelper.ExecuteScript(@"
string MakeGreeting(name) { return ""Hello, "" + name + ""!""; }
MakeGreeting(""Unity"");
");
            Assert.AreEqual("Hello, Unity!", result);
        }

        [Test]
        public void Function_ReturnBool()
        {
            var result = _testHelper.ExecuteScript(@"
bool IsPositive(x) { return x > 0; }
IsPositive(42);
");
            Assert.AreEqual(true, result);
        }

        #endregion

        #region Complex Scenarios

        [Test]
        public void Function_UsedInExpression()
        {
            var result = _testHelper.ExecuteScript(@"
int Square(x) { return x * x; }
Square(3) + Square(4);
");
            Assert.AreEqual(25, result);
        }

        [Test]
        public void Function_NestedCalls()
        {
            var result = _testHelper.ExecuteScript(@"
int Inc(x) { return x + 1; }
Inc(Inc(Inc(0)));
");
            Assert.AreEqual(3, result);
        }

        [Test]
        public void Function_WithConditionalExpression()
        {
            var result = _testHelper.ExecuteScript(@"
int Clamp(val, min, max) {
    return val < min ? min : (val > max ? max : val);
}
Clamp(15, 0, 10);
");
            Assert.AreEqual(10, result);
        }

        [Test]
        public void Function_UserOverridesBuiltin()
        {
            // 用户函数优先于内置函数
            var result = _testHelper.ExecuteScript(@"
string print(msg) { return ""custom: "" + msg; }
var r = print(""test"");
r;
");
            Assert.AreEqual("custom: test", result);
        }

        #endregion
    }
}
