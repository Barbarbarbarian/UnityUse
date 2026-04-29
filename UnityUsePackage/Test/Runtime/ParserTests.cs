using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.Test
{
	/// <summary>
    /// Script Executor 测试套件
    /// 测试词法分析、语法分析和执行器功能
    /// </summary>
    [TestFixture]
    public class ParserTests
    {
	    private readonly TestHelper _testHelper = new TestHelper();

	    
        #region Parser Tests

        [Test]
        public void Parser_Parses_Literal_Expressions()
        {
            var parser = new Parser(new Lexer("42;").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);
            var exprStmt = program.Statements[0] as ExpressionStatement;
            Assert.IsNotNull(exprStmt);

            var literal = exprStmt.Expression as LiteralExpression;
            Assert.IsNotNull(literal);
            Assert.AreEqual(42, literal.Value);
            Assert.AreEqual(LiteralType.Integer, literal.Type);
        }

        [Test]
        public void Parser_Parses_Binary_Expressions()
        {
            var parser = new Parser(new Lexer("1 + 2 * 3;").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var binary = exprStmt.Expression as BinaryExpression;

            Assert.IsNotNull(binary);
            Assert.AreEqual(TokenType.Plus, binary.Operator);

            var left = binary.Left as LiteralExpression;
            Assert.AreEqual(1, left.Value);

            var right = binary.Right as BinaryExpression;
            Assert.AreEqual(TokenType.Asterisk, right.Operator);
        }

        [Test]
        public void Parser_Parses_Conditional_Expression()
        {
            var tokens = new Lexer("true ? 1 : 0;").Tokenize();
            var parser = new Parser(tokens);
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var exprStmt = program.Statements[0] as ExpressionStatement;
            Assert.IsNotNull(exprStmt);

            var conditional = exprStmt.Expression as ConditionalExpression;
            Assert.IsNotNull(conditional, "Should parse as ConditionalExpression");

            var condition = conditional.Condition as LiteralExpression;
            Assert.AreEqual(true, condition.Value);

            var trueExpr = conditional.TrueExpression as LiteralExpression;
            Assert.AreEqual(1, trueExpr.Value);

            var falseExpr = conditional.FalseExpression as LiteralExpression;
            Assert.AreEqual(0, falseExpr.Value);
        }

        [Test]
        public void Parser_Parses_Nested_Conditional_Expressions()
        {
            // 右结合测试: a ? b : c ? d : e  =>  a ? b : (c ? d : e)
            var tokens = new Lexer("1 ? 2 : 3 ? 4 : 5;").Tokenize();
            var parser = new Parser(tokens);
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var outer = exprStmt.Expression as ConditionalExpression;

            Assert.IsNotNull(outer);

            // true 分支应该是 2
            var trueExpr = outer.TrueExpression as LiteralExpression;
            Assert.AreEqual(2, trueExpr.Value);

            // false 分支应该是另一个条件表达式
            var inner = outer.FalseExpression as ConditionalExpression;
            Assert.IsNotNull(inner, "False branch should be another conditional (right-associative)");
        }

        [Test]
        public void Parser_Parses_Member_Access()
        {
            var parser = new Parser(new Lexer("a.b.c;").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var member = exprStmt.Expression as MemberAccessExpression;

            Assert.IsNotNull(member);
            Assert.AreEqual("c", member.MemberName);

            var innerMember = member.Target as MemberAccessExpression;
            Assert.IsNotNull(innerMember);
            Assert.AreEqual("b", innerMember.MemberName);
        }

        [Test]
        public void Parser_Parses_Method_Call()
        {
            var parser = new Parser(new Lexer("obj.Method(1, 2);").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var call = exprStmt.Expression as MethodCallExpression;

            Assert.IsNotNull(call);
            Assert.AreEqual("Method", call.MethodName);
            Assert.AreEqual(2, call.Arguments.Count);
        }

        [Test]
        public void Parser_Parses_Generic_Method_Call()
        {
            var parser = new Parser(new Lexer("GetComponent<Rigidbody>();").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var call = exprStmt.Expression as MethodCallExpression;

            Assert.IsNotNull(call);
            Assert.AreEqual("GetComponent", call.MethodName);
            Assert.AreEqual("Rigidbody", call.TypeArgument);
        }

        [Test]
        public void Parser_Parses_Generic_Method_Call_With_Arguments()
        {
            // 测试带参数的泛型方法调用
            var parser = new Parser(new Lexer("GetComponentsInChildren<Button>(true);").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var call = exprStmt.Expression as MethodCallExpression;

            Assert.IsNotNull(call, "Should parse as MethodCallExpression");
            Assert.AreEqual("GetComponentsInChildren", call.MethodName);
            Assert.AreEqual("Button", call.TypeArgument);
            Assert.AreEqual(1, call.Arguments.Count);

            var arg = call.Arguments[0] as LiteralExpression;
            Assert.IsNotNull(arg, "Argument should be LiteralExpression");
            Assert.AreEqual(true, arg.Value);
            Assert.AreEqual(LiteralType.Boolean, arg.Type);
        }

        [Test]
        public void Parser_Parses_Generic_Method_Call_With_Arguments_Member_Access()
        {
            // 测试成员访问后的带参数泛型方法调用
            var parser = new Parser(new Lexer("obj.GetComponentsInChildren<Button>(true);").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var call = exprStmt.Expression as MethodCallExpression;

            Assert.IsNotNull(call, "Should parse as MethodCallExpression");
            Assert.AreEqual("GetComponentsInChildren", call.MethodName);
            Assert.AreEqual("Button", call.TypeArgument);
            Assert.AreEqual(1, call.Arguments.Count);

            var arg = call.Arguments[0] as LiteralExpression;
            Assert.IsNotNull(arg, "Argument should be LiteralExpression");
            Assert.AreEqual(true, arg.Value);

            // 验证 Target 是 obj
            var target = call.Target as IdentifierExpression;
            Assert.IsNotNull(target, "Target should be IdentifierExpression");
            Assert.AreEqual("obj", target.Name);
        }

        [Test]
        public void Parser_Parses_Generic_Method_Call_With_Dotted_Type()
        {
            // 测试带命名空间的泛型类型参数
            var parser = new Parser(new Lexer("AddComponent<UnityEngine.UI.Image>();").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var call = exprStmt.Expression as MethodCallExpression;

            Assert.IsNotNull(call);
            Assert.AreEqual("AddComponent", call.MethodName);
            Assert.AreEqual("UnityEngine.UI.Image", call.TypeArgument);
        }

        [Test]
        public void Parser_Parses_Generic_Method_Call_With_Dotted_Type_Member_Access()
        {
            // 测试成员访问后的泛型调用
            var parser = new Parser(new Lexer("obj.AddComponent<UnityEngine.UI.Image>();").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var call = exprStmt.Expression as MethodCallExpression;

            Assert.IsNotNull(call);
            Assert.AreEqual("AddComponent", call.MethodName);
            Assert.AreEqual("UnityEngine.UI.Image", call.TypeArgument);

            // call.Target 应该是 IdentifierExpression (obj)
            // 因为解析器将 obj.AddComponent<UnityEngine.UI.Image>() 解析为：
            // Target = obj (IdentifierExpression), MethodName = "AddComponent"
            var targetIdentifier = call.Target as IdentifierExpression;
            Assert.IsNotNull(targetIdentifier, "Target should be IdentifierExpression");
            Assert.AreEqual("obj", targetIdentifier.Name);
        }

        [Test]
        public void Parser_Parses_Generic_Method_Call_With_Two_Part_Dotted_Type()
        {
            // 测试两部分命名空间
            var parser = new Parser(new Lexer("GetComponent<UnityEngine.CanvasRenderer>();").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var call = exprStmt.Expression as MethodCallExpression;

            Assert.IsNotNull(call);
            Assert.AreEqual("GetComponent", call.MethodName);
            Assert.AreEqual("UnityEngine.CanvasRenderer", call.TypeArgument);
        }

        [Test]
        public void Parser_Parses_Var_Declaration()
        {
            var parser = new Parser(new Lexer("var x = 10;").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var varDecl = program.Statements[0] as VarDeclaration;
            Assert.IsNotNull(varDecl);
            Assert.AreEqual("x", varDecl.Name);

            var initializer = varDecl.Initializer as LiteralExpression;
            Assert.AreEqual(10, initializer.Value);
        }

        #region Explicit Type Declaration Tests

        [Test]
        public void Parser_Parses_Explicit_Type_Declaration()
        {
            // 测试显式类型声明（无初始值）
            var parser = new Parser(new Lexer("Button saveBtn;").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var varDecl = program.Statements[0] as VarDeclaration;
            Assert.IsNotNull(varDecl, "Should parse as VarDeclaration");
            Assert.AreEqual("Button", varDecl.TypeName);
            Assert.AreEqual("saveBtn", varDecl.Name);
            Assert.IsNull(varDecl.Initializer);
        }

        [Test]
        public void Parser_Parses_Explicit_Type_Declaration_With_Null_Initializer()
        {
            // 测试显式类型声明（带 null 初始值）
            var parser = new Parser(new Lexer("Button saveBtn = null;").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var varDecl = program.Statements[0] as VarDeclaration;
            Assert.IsNotNull(varDecl, "Should parse as VarDeclaration");
            Assert.AreEqual("Button", varDecl.TypeName);
            Assert.AreEqual("saveBtn", varDecl.Name);
            Assert.IsNotNull(varDecl.Initializer);

            var literal = varDecl.Initializer as LiteralExpression;
            Assert.IsNotNull(literal);
            Assert.IsNull(literal.Value);
        }

        [Test]
        public void Parser_Parses_Explicit_Type_Declaration_With_Initializer()
        {
            // 测试带初始值的显式类型声明
            var parser = new Parser(new Lexer("GameObject obj = new GameObject(\"Test\");").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var varDecl = program.Statements[0] as VarDeclaration;
            Assert.IsNotNull(varDecl);
            Assert.AreEqual("GameObject", varDecl.TypeName);
            Assert.AreEqual("obj", varDecl.Name);
            Assert.IsNotNull(varDecl.Initializer);
            Assert.IsInstanceOf<NewObjectExpression>(varDecl.Initializer);
        }

        [Test]
        public void Parser_Parses_Builtin_Type_Declaration_Stores_TypeName()
        {
            // 测试内置类型声明也存储 TypeName
            var parser = new Parser(new Lexer("int health = 100;").Tokenize());
            var program = parser.Parse();

            var varDecl = program.Statements[0] as VarDeclaration;
            Assert.IsNotNull(varDecl);
            Assert.AreEqual("int", varDecl.TypeName);
            Assert.AreEqual("health", varDecl.Name);
        }

        [Test]
        public void Parser_Parses_Var_Declaration_Has_Null_TypeName()
        {
            // 测试 var 声明的 TypeName 为 null
            var parser = new Parser(new Lexer("var name = \"Player\";").Tokenize());
            var program = parser.Parse();

            var varDecl = program.Statements[0] as VarDeclaration;
            Assert.IsNotNull(varDecl);
            Assert.IsNull(varDecl.TypeName);
            Assert.AreEqual("name", varDecl.Name);
        }

        [Test]
        public void Parser_Distinguishes_Method_Call_From_Type_Declaration()
        {
            // 测试区分方法调用和类型声明
            // Button(obj) 应该解析为方法调用，不是类型声明
            var parser = new Parser(new Lexer("Button(obj);").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);
            Assert.IsInstanceOf<ExpressionStatement>(program.Statements[0]);

            var exprStmt = program.Statements[0] as ExpressionStatement;
            Assert.IsInstanceOf<MethodCallExpression>(exprStmt.Expression);
        }

        [Test]
        public void Parser_Parses_Multiple_Explicit_Type_Declarations()
        {
            // 测试多个显式类型声明
            var source = @"Button btn = null;
GameObject go = null;
Transform t = go.transform;";
            var parser = new Parser(new Lexer(source).Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(3, program.Statements.Count);

            var decl1 = program.Statements[0] as VarDeclaration;
            Assert.IsNotNull(decl1);
            Assert.AreEqual("Button", decl1.TypeName);
            Assert.AreEqual("btn", decl1.Name);

            var decl2 = program.Statements[1] as VarDeclaration;
            Assert.IsNotNull(decl2);
            Assert.AreEqual("GameObject", decl2.TypeName);
            Assert.AreEqual("go", decl2.Name);

            var decl3 = program.Statements[2] as VarDeclaration;
            Assert.IsNotNull(decl3);
            Assert.AreEqual("Transform", decl3.TypeName);
            Assert.AreEqual("t", decl3.Name);
        }

        #endregion

        [Test]
        public void Parser_Parses_If_Statement()
        {
            var parser = new Parser(new Lexer("if (true) { 1; } else { 0; }").Tokenize());
            var program = parser.Parse();

            var ifStmt = program.Statements[0] as IfStatement;
            Assert.IsNotNull(ifStmt);
            Assert.IsNotNull(ifStmt.Condition);
            Assert.IsNotNull(ifStmt.ThenBranch);
            Assert.IsNotNull(ifStmt.ElseBranch);
        }

        [Test]
        public void Parser_Parses_For_Loop()
        {
            var parser = new Parser(new Lexer("for (var i = 0; i < 10; i++) { }").Tokenize());
            var program = parser.Parse();

            var forStmt = program.Statements[0] as ForStatement;
            Assert.IsNotNull(forStmt);
            Assert.IsNotNull(forStmt.Initializer);
            Assert.IsNotNull(forStmt.Condition);
            Assert.IsNotNull(forStmt.Iterator);
            Assert.IsNotNull(forStmt.Body);
        }

        [Test]
        public void Parser_Parses_Foreach_Loop()
        {
            var parser = new Parser(new Lexer("foreach (var item in items) { }").Tokenize());
            var program = parser.Parse();

            var foreachStmt = program.Statements[0] as ForEachStatement;
            Assert.IsNotNull(foreachStmt);
            Assert.AreEqual("item", foreachStmt.VariableName);
            Assert.IsNull(foreachStmt.TypeName);
        }

        [Test]
        public void Parser_Parses_Foreach_With_Explicit_Type()
        {
            var parser = new Parser(new Lexer("foreach (Transform child in transform) { }").Tokenize());
            var program = parser.Parse();

            var foreachStmt = program.Statements[0] as ForEachStatement;
            Assert.IsNotNull(foreachStmt);
            Assert.AreEqual("Transform", foreachStmt.TypeName);
            Assert.AreEqual("child", foreachStmt.VariableName);
        }

        [Test]
        public void Parser_Parses_Increment_Decrement()
        {
            // 前缀
            var parser1 = new Parser(new Lexer("++i;").Tokenize());
            var program1 = parser1.Parse();
            var inc1 = (program1.Statements[0] as ExpressionStatement).Expression as IncrementExpression;
            Assert.IsTrue(inc1.IsPrefix);
            Assert.AreEqual(TokenType.PlusPlus, inc1.Operator);

            // 后缀
            var parser2 = new Parser(new Lexer("i--;").Tokenize());
            var program2 = parser2.Parse();
            var inc2 = (program2.Statements[0] as ExpressionStatement).Expression as IncrementExpression;
            Assert.IsFalse(inc2.IsPrefix);
            Assert.AreEqual(TokenType.MinusMinus, inc2.Operator);
        }

        [Test]
        public void Parser_Parses_Implicitly_Typed_Array()
        {
            var parser = new Parser(new Lexer("new[] { 1, 2, 3 };").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var exprStmt = program.Statements[0] as ExpressionStatement;
            Assert.IsNotNull(exprStmt);

            var arrayLiteral = exprStmt.Expression as ArrayLiteralExpression;
            Assert.IsNotNull(arrayLiteral, "Should parse as ArrayLiteralExpression");
            Assert.AreEqual(3, arrayLiteral.Elements.Count);
        }

        [Test]
        public void Parser_Parses_Empty_Implicitly_Typed_Array()
        {
            var parser = new Parser(new Lexer("new[] { };").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var arrayLiteral = exprStmt.Expression as ArrayLiteralExpression;

            Assert.IsNotNull(arrayLiteral);
            Assert.AreEqual(0, arrayLiteral.Elements.Count);
        }

        [Test]
        public void Parser_Parses_Nested_Implicitly_Typed_Array()
        {
            var parser = new Parser(new Lexer("new[] { new[] { 1, 2 }, new[] { 3, 4 } };").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var outerArray = exprStmt.Expression as ArrayLiteralExpression;

            Assert.IsNotNull(outerArray);
            Assert.AreEqual(2, outerArray.Elements.Count);

            var innerArray1 = outerArray.Elements[0] as ArrayLiteralExpression;
            Assert.IsNotNull(innerArray1);
            Assert.AreEqual(2, innerArray1.Elements.Count);
        }

        [Test]
        public void Parser_Parses_Implicitly_Typed_Array_With_Complex_Expressions()
        {
            var parser = new Parser(new Lexer("new[] { 1 + 2, new Vector3(1, 0, 0), \"test\" };").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var arrayLiteral = exprStmt.Expression as ArrayLiteralExpression;

            Assert.IsNotNull(arrayLiteral);
            Assert.AreEqual(3, arrayLiteral.Elements.Count);

            // First element should be a binary expression
            Assert.IsInstanceOf<BinaryExpression>(arrayLiteral.Elements[0]);

            // Second element should be a new expression
            Assert.IsInstanceOf<NewObjectExpression>(arrayLiteral.Elements[1]);

            // Third element should be a string literal
            Assert.IsInstanceOf<LiteralExpression>(arrayLiteral.Elements[2]);
        }

        [Test]
        public void Parser_Parses_New_Array_Initializer()
        {
            // 测试 C# 风格数组初始化语法: new Type[] { ... }
            var parser = new Parser(new Lexer("new Vector3[] { new Vector3(-10, 0, -10), new Vector3(10, 0, -10) };").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            Assert.IsNotNull(exprStmt);

            // 应该解析为 ArrayLiteralExpression
            var arrayLiteral = exprStmt.Expression as ArrayLiteralExpression;
            Assert.IsNotNull(arrayLiteral, "new Type[] { } should parse as ArrayLiteralExpression");
            Assert.AreEqual(2, arrayLiteral.Elements.Count);

            // 验证元素是 NewObjectExpression
            Assert.IsInstanceOf<NewObjectExpression>(arrayLiteral.Elements[0]);
            Assert.IsInstanceOf<NewObjectExpression>(arrayLiteral.Elements[1]);
        }

        [Test]
        public void Parser_Parses_New_Empty_Array_Initializer()
        {
            // 测试空数组初始化
            var parser = new Parser(new Lexer("new int[] {};").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var arrayLiteral = exprStmt.Expression as ArrayLiteralExpression;

            Assert.IsNotNull(arrayLiteral);
            Assert.AreEqual(0, arrayLiteral.Elements.Count);
        }

        [Test]
        public void Parser_Parses_Multiline_New_Array_Initializer()
        {
            // 测试多行 C# 风格数组初始化
            var source = @"var positions = new Vector3[] {
    new Vector3(-10, 0, -10),
    new Vector3(10, 0, -10),
    new Vector3(10, 0, 10),
    new Vector3(-10, 0, 10)
};";
            var parser = new Parser(new Lexer(source).Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var varDecl = program.Statements[0] as VarDeclaration;
            Assert.IsNotNull(varDecl, "Should parse as VarDeclaration");
            Assert.AreEqual("positions", varDecl.Name);

            var arrayLiteral = varDecl.Initializer as ArrayLiteralExpression;
            Assert.IsNotNull(arrayLiteral, "Initializer should be ArrayLiteralExpression");
            Assert.AreEqual(4, arrayLiteral.Elements.Count);

            // 验证每个元素都是 NewObjectExpression
            foreach (var element in arrayLiteral.Elements)
            {
                Assert.IsInstanceOf<NewObjectExpression>(element);
            }
        }

        [Test]
        public void Parser_Parses_Multiline_Anonymous_Object()
        {
            // 测试多行匿名对象
            var source = @"var player = new {
    name = ""Hero"",
    position = new { x = 0, y = 0, z = 0 },
    stats = new { attack = 10, defense = 5 }
};";
            var parser = new Parser(new Lexer(source).Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var varDecl = program.Statements[0] as VarDeclaration;
            Assert.IsNotNull(varDecl);
            Assert.AreEqual("player", varDecl.Name);

            var objLiteral = varDecl.Initializer as ObjectLiteralExpression;
            Assert.IsNotNull(objLiteral, "Initializer should be ObjectLiteralExpression");
            Assert.AreEqual(3, objLiteral.Properties.Count);
        }

        [Test]
        public void Parser_Parses_Multiline_Implicitly_Typed_Array()
        {
            // 测试多行隐式类型数组
            var source = @"var items = new[] {
    new Vector3(-2, 0, 0),
    new Vector3(0, 0, 0),
    new Vector3(2, 0, 0)
};";
            var parser = new Parser(new Lexer(source).Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var varDecl = program.Statements[0] as VarDeclaration;
            Assert.IsNotNull(varDecl);
            Assert.AreEqual("items", varDecl.Name);

            var arrayLiteral = varDecl.Initializer as ArrayLiteralExpression;
            Assert.IsNotNull(arrayLiteral, "Initializer should be ArrayLiteralExpression");
            Assert.AreEqual(3, arrayLiteral.Elements.Count);
        }

        [Test]
        public void Parser_Parses_Continue_Statement()
        {
            var parser = new Parser(new Lexer("continue;").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);
            Assert.IsInstanceOf<ContinueStatement>(program.Statements[0]);
        }

        [Test]
        public void Parser_Parses_Break_Statement()
        {
            var parser = new Parser(new Lexer("break;").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);
            Assert.IsInstanceOf<BreakStatement>(program.Statements[0]);
        }

        [Test]
        public void Parser_Parses_If_With_Continue()
        {
            // 测试 if 语句中的 continue
            var parser = new Parser(new Lexer("if (i < 1) continue;").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);
            var ifStmt = program.Statements[0] as IfStatement;
            Assert.IsNotNull(ifStmt);
            Assert.IsInstanceOf<ContinueStatement>(ifStmt.ThenBranch);
        }

        [Test]
        public void Parser_Parses_Compound_Assignment()
        {
            // 测试 +=
            var parser1 = new Parser(new Lexer("i += 2;").Tokenize());
            var program1 = parser1.Parse();
            var assign1 = program1.Statements[0] as Assignment;
            Assert.IsNotNull(assign1);
            var binary1 = assign1.Value as BinaryExpression;
            Assert.IsNotNull(binary1);
            Assert.AreEqual(TokenType.Plus, binary1.Operator);

            // 测试 -=
            var parser2 = new Parser(new Lexer("x -= 5;").Tokenize());
            var program2 = parser2.Parse();
            var assign2 = program2.Statements[0] as Assignment;
            Assert.IsNotNull(assign2);
            var binary2 = assign2.Value as BinaryExpression;
            Assert.IsNotNull(binary2);
            Assert.AreEqual(TokenType.Minus, binary2.Operator);
        }

        [Test]
        public void Parser_Parses_As_Expression()
        {
            var parser = new Parser(new Lexer("obj as GameObject;").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var exprStmt = program.Statements[0] as ExpressionStatement;
            Assert.IsNotNull(exprStmt);

            var asExpr = exprStmt.Expression as AsExpression;
            Assert.IsNotNull(asExpr, "Should parse as AsExpression");

            var target = asExpr.Expression as IdentifierExpression;
            Assert.IsNotNull(target);
            Assert.AreEqual("obj", target.Name);
            Assert.AreEqual("GameObject", asExpr.TypeName);
        }

        [Test]
        public void Parser_Parses_As_Expression_With_Method_Call()
        {
            // 测试方法调用后跟 as: PrefabUtility.InstantiatePrefab(prefab) as GameObject
            var parser = new Parser(new Lexer("PrefabUtility.InstantiatePrefab(prefab) as GameObject;").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            Assert.IsNotNull(exprStmt);

            var asExpr = exprStmt.Expression as AsExpression;
            Assert.IsNotNull(asExpr, "Should parse as AsExpression");
            Assert.AreEqual("GameObject", asExpr.TypeName);

            var methodCall = asExpr.Expression as MethodCallExpression;
            Assert.IsNotNull(methodCall);
            Assert.AreEqual("InstantiatePrefab", methodCall.MethodName);
        }

        [Test]
        public void Parser_Parses_As_Expression_Precedence()
        {
            // 测试优先级: a || b as T 应该解析为 a || (b as T)
            var parser = new Parser(new Lexer("true || obj as GameObject;").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var binary = exprStmt.Expression as BinaryExpression;

            Assert.IsNotNull(binary);
            Assert.AreEqual(TokenType.PipePipe, binary.Operator);

            // 右边应该是 AsExpression
            var asExpr = binary.Right as AsExpression;
            Assert.IsNotNull(asExpr, "Right side should be AsExpression");
        }

        #endregion

        #region Anonymous Object Tests

        [Test]
        public void Parser_Parses_Empty_Anonymous_Object()
        {
            var parser = new Parser(new Lexer("new { };").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var objLiteral = exprStmt.Expression as ObjectLiteralExpression;

            Assert.IsNotNull(objLiteral, "Should parse as ObjectLiteralExpression");
            Assert.AreEqual(0, objLiteral.Properties.Count);
        }

        [Test]
        public void Parser_Parses_Anonymous_Object_WithIdentifierKeys()
        {
            var parser = new Parser(new Lexer("new { name = \"Player\", health = 100 };").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var objLiteral = exprStmt.Expression as ObjectLiteralExpression;

            Assert.IsNotNull(objLiteral);
            Assert.AreEqual(2, objLiteral.Properties.Count);
            Assert.AreEqual("name", objLiteral.Properties[0].Key);
            Assert.AreEqual("health", objLiteral.Properties[1].Key);
        }


        [Test]
        public void Parser_Parses_Nested_Anonymous_Object()
        {
            var parser = new Parser(new Lexer("new { pos = new { x = 0, y = 0 } };").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var outer = exprStmt.Expression as ObjectLiteralExpression;

            Assert.IsNotNull(outer);
            Assert.AreEqual(1, outer.Properties.Count);
            Assert.AreEqual("pos", outer.Properties[0].Key);

            var inner = outer.Properties[0].Value as ObjectLiteralExpression;
            Assert.IsNotNull(inner);
            Assert.AreEqual(2, inner.Properties.Count);
        }

        [Test]
        public void Parser_Parses_Anonymous_Object_With_Complex_Values()
        {
            var parser = new Parser(new Lexer("new { pos = new Vector3(1, 2, 3), items = new[] { 1, 2, 3 } };").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var objLiteral = exprStmt.Expression as ObjectLiteralExpression;

            Assert.IsNotNull(objLiteral);
            Assert.AreEqual(2, objLiteral.Properties.Count);

            // First value should be NewObjectExpression
            Assert.IsInstanceOf<NewObjectExpression>(objLiteral.Properties[0].Value);

            // Second value should be ArrayLiteralExpression
            Assert.IsInstanceOf<ArrayLiteralExpression>(objLiteral.Properties[1].Value);
        }

        #endregion

        #region Generic Type Tests

        [Test]
        public void Parser_Parses_Generic_Type_Instantiation()
        {
            var parser = new Parser(new Lexer("new List<string>();").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var newExpr = exprStmt.Expression as NewObjectExpression;

            Assert.IsNotNull(newExpr);
            Assert.AreEqual("List<string>", newExpr.TypeName);
        }

        [Test]
        public void Parser_Parses_Generic_Type_With_Multiple_Arguments()
        {
            var parser = new Parser(new Lexer("new Dictionary<string, int>();").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var newExpr = exprStmt.Expression as NewObjectExpression;

            Assert.IsNotNull(newExpr);
            Assert.AreEqual("Dictionary<string, int>", newExpr.TypeName);
        }

        [Test]
        public void Parser_Parses_Generic_Type_With_Namespace()
        {
            var parser = new Parser(new Lexer("new System.Collections.Generic.List<string>();").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var newExpr = exprStmt.Expression as NewObjectExpression;

            Assert.IsNotNull(newExpr);
            Assert.AreEqual("System.Collections.Generic.List<string>", newExpr.TypeName);
        }

        [Test]
        public void Parser_Parses_Generic_Type_With_TypeKeyword_Argument()
        {
            var parser = new Parser(new Lexer("new List<int>();").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var newExpr = exprStmt.Expression as NewObjectExpression;

            Assert.IsNotNull(newExpr);
            Assert.AreEqual("List<int>", newExpr.TypeName);
        }

        [Test]
        public void Parser_Parses_Generic_Type_With_Constructor_Arguments()
        {
            var parser = new Parser(new Lexer("new List<string>(10);").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var newExpr = exprStmt.Expression as NewObjectExpression;

            Assert.IsNotNull(newExpr);
            Assert.AreEqual("List<string>", newExpr.TypeName);
            Assert.AreEqual(1, newExpr.Arguments.Count);
        }

        #endregion

        #region Cast Expression Tests

        [Test]
        public void Parser_Parses_Cast_Expression()
        {
            // 基本类型转换 (int)floatVar
            var parser = new Parser(new Lexer("(int)3.14f;").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var exprStmt = program.Statements[0] as ExpressionStatement;
            Assert.IsNotNull(exprStmt);

            var castExpr = exprStmt.Expression as CastExpression;
            Assert.IsNotNull(castExpr, "Should parse as CastExpression");
            Assert.AreEqual("int", castExpr.TypeName);

            var literal = castExpr.Expression as LiteralExpression;
            Assert.IsNotNull(literal);
            Assert.AreEqual(3.14f, literal.Value);
        }

        [Test]
        public void Parser_Parses_Cast_Expression_With_Variable()
        {
            // 带变量的类型转换
            var parser = new Parser(new Lexer("(int)myFloat;").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var castExpr = exprStmt.Expression as CastExpression;

            Assert.IsNotNull(castExpr, "Should parse as CastExpression");
            Assert.AreEqual("int", castExpr.TypeName);

            var ident = castExpr.Expression as IdentifierExpression;
            Assert.IsNotNull(ident);
            Assert.AreEqual("myFloat", ident.Name);
        }

        [Test]
        public void Parser_Parses_Cast_Expression_With_Type_Keyword()
        {
            // 使用类型关键字 (float)intValue
            var parser = new Parser(new Lexer("(float)intValue;").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var castExpr = exprStmt.Expression as CastExpression;

            Assert.IsNotNull(castExpr, "Should parse as CastExpression");
            Assert.AreEqual("float", castExpr.TypeName);
        }

        [Test]
        public void Parser_Parses_Cast_Expression_Nested()
        {
            // 嵌套类型转换 (int)(float)value
            var parser = new Parser(new Lexer("(int)(float)3.14;").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var outerCast = exprStmt.Expression as CastExpression;

            Assert.IsNotNull(outerCast, "Outer should be CastExpression");
            Assert.AreEqual("int", outerCast.TypeName);

            var innerCast = outerCast.Expression as CastExpression;
            Assert.IsNotNull(innerCast, "Inner should be CastExpression");
            Assert.AreEqual("float", innerCast.TypeName);
        }

        [Test]
        public void Parser_Parses_Cast_Expression_With_Complex_Expression()
        {
            // 复杂表达式类型转换 (int)(1.5 + 2.5)
            // castExpr.Expression 应该是 ParenthesizedExpression，其中包含 BinaryExpression
            var parser = new Parser(new Lexer("(int)(1.5 + 2.5);").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var castExpr = exprStmt.Expression as CastExpression;

            Assert.IsNotNull(castExpr, "Should parse as CastExpression");
            Assert.AreEqual("int", castExpr.TypeName);

            // 内部应该是 ParenthesizedExpression
            var paren = castExpr.Expression as ParenthesizedExpression;
            Assert.IsNotNull(paren, "Inner should be ParenthesizedExpression");

            // ParenthesizedExpression 内部是 BinaryExpression
            var binary = paren.Expression as BinaryExpression;
            Assert.IsNotNull(binary, "Parenthesized content should be BinaryExpression");
        }

        [Test]
        public void Parser_Parses_Cast_Expression_With_Generic_Type()
        {
            // 泛型类型转换 (List<int>)obj
            var parser = new Parser(new Lexer("(List<int>)obj;").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var castExpr = exprStmt.Expression as CastExpression;

            Assert.IsNotNull(castExpr, "Should parse as CastExpression");
            Assert.AreEqual("List<int>", castExpr.TypeName);
        }

        [Test]
        public void Parser_Distinguishes_Cast_From_Parenthesized()
        {
            // 区分括号表达式和类型转换
            // (a + b) * c 应该是括号表达式
            var parser = new Parser(new Lexer("(a + b) * c;").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var binary = exprStmt.Expression as BinaryExpression;

            Assert.IsNotNull(binary, "Should parse as BinaryExpression");
            Assert.AreEqual(TokenType.Asterisk, binary.Operator);

            // 左边应该是括号表达式
            var paren = binary.Left as ParenthesizedExpression;
            Assert.IsNotNull(paren, "Left should be ParenthesizedExpression");
        }

        [Test]
        public void Parser_Parses_Cast_Then_Member_Access()
        {
            // 类型转换后成员访问 ((Component)obj).gameObject
            var parser = new Parser(new Lexer("((Component)obj).gameObject;").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var memberAccess = exprStmt.Expression as MemberAccessExpression;

            Assert.IsNotNull(memberAccess, "Should parse as MemberAccessExpression");
            Assert.AreEqual("gameObject", memberAccess.MemberName);

            var paren = memberAccess.Target as ParenthesizedExpression;
            Assert.IsNotNull(paren);

            var castExpr = paren.Expression as CastExpression;
            Assert.IsNotNull(castExpr, "Inner should be CastExpression");
            Assert.AreEqual("Component", castExpr.TypeName);
        }

        [Test]
        public void Parser_Parses_Cast_And_As_Precedence()
        {
            // 类型转换和 as 的优先级测试
            // (int)obj as float 应该解析为 ((int)obj) as float
            var parser = new Parser(new Lexer("(int)obj as float;").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var asExpr = exprStmt.Expression as AsExpression;

            Assert.IsNotNull(asExpr, "Should parse as AsExpression");
            Assert.AreEqual("float", asExpr.TypeName);

            var castExpr = asExpr.Expression as CastExpression;
            Assert.IsNotNull(castExpr, "Inner should be CastExpression");
            Assert.AreEqual("int", castExpr.TypeName);
        }

        #endregion
    }
}
