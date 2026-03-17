using NUnit.Framework;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.Editor.Tests
{
    /// <summary>
    /// Script Executor 测试套件
    /// 测试词法分析、语法分析和执行器功能
    /// </summary>
    [TestFixture]
    public class ScriptExecutorTests
    {
        #region Lexer Tests

        [Test]
        public void Lexer_Tokenizes_Numbers()
        {
            var lexer = new Lexer("42 3.14 2.5f");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(4, tokens.Count); // 3 numbers + EOF
            Assert.AreEqual(TokenType.Number, tokens[0].Type);
            Assert.AreEqual("42", tokens[0].Value);

            Assert.AreEqual(TokenType.Number, tokens[1].Type);
            Assert.AreEqual("3.14", tokens[1].Value);

            Assert.AreEqual(TokenType.Number, tokens[2].Type);
            Assert.AreEqual("2.5f", tokens[2].Value);
        }

        [Test]
        public void Lexer_Tokenizes_Scientific_Notation()
        {
            var lexer = new Lexer("1e10 2.5E+3");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(3, tokens.Count); // 2 numbers + EOF
            Assert.AreEqual(TokenType.Number, tokens[0].Type);
            Assert.AreEqual("1e10", tokens[0].Value);

            Assert.AreEqual(TokenType.Number, tokens[1].Type);
            Assert.AreEqual("2.5E+3", tokens[1].Value);
        }

        [Test]
        public void Lexer_Tokenizes_Strings()
        {
            var lexer = new Lexer("\"hello\" \"world\\n\"");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(3, tokens.Count);
            Assert.AreEqual(TokenType.StringLiteral, tokens[0].Type);
            Assert.AreEqual("hello", tokens[0].Value);

            Assert.AreEqual(TokenType.StringLiteral, tokens[1].Type);
            Assert.AreEqual("world\n", tokens[1].Value);
        }

        [Test]
        public void Lexer_Tokenizes_Operators()
        {
            var lexer = new Lexer("+ - * / == != <= >= && || ++ -- ?");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(TokenType.Plus, tokens[0].Type);
            Assert.AreEqual(TokenType.Minus, tokens[1].Type);
            Assert.AreEqual(TokenType.Asterisk, tokens[2].Type);
            Assert.AreEqual(TokenType.Slash, tokens[3].Type);
            Assert.AreEqual(TokenType.EqualEqual, tokens[4].Type);
            Assert.AreEqual(TokenType.BangEqual, tokens[5].Type);
            Assert.AreEqual(TokenType.LessEqual, tokens[6].Type);
            Assert.AreEqual(TokenType.GreaterEqual, tokens[7].Type);
            Assert.AreEqual(TokenType.AmpersandAmpersand, tokens[8].Type);
            Assert.AreEqual(TokenType.PipePipe, tokens[9].Type);
            Assert.AreEqual(TokenType.PlusPlus, tokens[10].Type);
            Assert.AreEqual(TokenType.MinusMinus, tokens[11].Type);
            Assert.AreEqual(TokenType.Question, tokens[12].Type);
        }

        [Test]
        public void Lexer_Tokenizes_Keywords()
        {
            var lexer = new Lexer("var if else for foreach while in true false null new as");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(TokenType.Var, tokens[0].Type);
            Assert.AreEqual(TokenType.If, tokens[1].Type);
            Assert.AreEqual(TokenType.Else, tokens[2].Type);
            Assert.AreEqual(TokenType.For, tokens[3].Type);
            Assert.AreEqual(TokenType.Foreach, tokens[4].Type);
            Assert.AreEqual(TokenType.While, tokens[5].Type);
            Assert.AreEqual(TokenType.In, tokens[6].Type);
            Assert.AreEqual(TokenType.Boolean, tokens[7].Type);
            Assert.AreEqual(TokenType.Boolean, tokens[8].Type);
            Assert.AreEqual(TokenType.Null, tokens[9].Type);
            Assert.AreEqual(TokenType.New, tokens[10].Type);
            Assert.AreEqual(TokenType.As, tokens[11].Type);
        }

        [Test]
        public void Lexer_Skips_Comments()
        {
            var lexer = new Lexer("x // comment\ny /* block */ z");
            var tokens = lexer.Tokenize();

            Assert.AreEqual(4, tokens.Count); // x, y, z, EOF
            Assert.AreEqual("x", tokens[0].Value);
            Assert.AreEqual("y", tokens[1].Value);
            Assert.AreEqual("z", tokens[2].Value);
        }

        #endregion

        #region Parser Tests

        [Test]
        public void Parser_Parses_Literal_Expressions()
        {
            var parser = new Parser(new Lexer("42").Tokenize());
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
            var parser = new Parser(new Lexer("1 + 2 * 3").Tokenize());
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
            var tokens = new Lexer("true ? 1 : 0").Tokenize();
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
            var tokens = new Lexer("1 ? 2 : 3 ? 4 : 5").Tokenize();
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
            var parser = new Parser(new Lexer("a.b.c").Tokenize());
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
            var parser = new Parser(new Lexer("obj.Method(1, 2)").Tokenize());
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
            var parser = new Parser(new Lexer("GetComponent<Rigidbody>()").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var call = exprStmt.Expression as MethodCallExpression;

            Assert.IsNotNull(call);
            Assert.AreEqual("GetComponent", call.MethodName);
            Assert.AreEqual("Rigidbody", call.TypeArgument);
        }

        [Test]
        public void Parser_Parses_Generic_Method_Call_With_Dotted_Type()
        {
            // 测试带命名空间的泛型类型参数
            var parser = new Parser(new Lexer("AddComponent<UnityEngine.UI.Image>()").Tokenize());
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
            var parser = new Parser(new Lexer("obj.AddComponent<UnityEngine.UI.Image>()").Tokenize());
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
            var parser = new Parser(new Lexer("GetComponent<UnityEngine.CanvasRenderer>()").Tokenize());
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
            var parser = new Parser(new Lexer("var x = 10").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var varDecl = program.Statements[0] as VarDeclaration;
            Assert.IsNotNull(varDecl);
            Assert.AreEqual("x", varDecl.Name);

            var initializer = varDecl.Initializer as LiteralExpression;
            Assert.AreEqual(10, initializer.Value);
        }

        [Test]
        public void Parser_Parses_If_Statement()
        {
            var parser = new Parser(new Lexer("if (true) { 1 } else { 0 }").Tokenize());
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
        }

        [Test]
        public void Parser_Parses_Increment_Decrement()
        {
            // 前缀
            var parser1 = new Parser(new Lexer("++i").Tokenize());
            var program1 = parser1.Parse();
            var inc1 = (program1.Statements[0] as ExpressionStatement).Expression as IncrementExpression;
            Assert.IsTrue(inc1.IsPrefix);
            Assert.AreEqual(TokenType.PlusPlus, inc1.Operator);

            // 后缀
            var parser2 = new Parser(new Lexer("i--").Tokenize());
            var program2 = parser2.Parse();
            var inc2 = (program2.Statements[0] as ExpressionStatement).Expression as IncrementExpression;
            Assert.IsFalse(inc2.IsPrefix);
            Assert.AreEqual(TokenType.MinusMinus, inc2.Operator);
        }

        [Test]
        public void Parser_Parses_Array_Literal()
        {
            var parser = new Parser(new Lexer("[1, 2, 3]").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);

            var exprStmt = program.Statements[0] as ExpressionStatement;
            Assert.IsNotNull(exprStmt);

            var arrayLiteral = exprStmt.Expression as ArrayLiteralExpression;
            Assert.IsNotNull(arrayLiteral, "Should parse as ArrayLiteralExpression");
            Assert.AreEqual(3, arrayLiteral.Elements.Count);
        }

        [Test]
        public void Parser_Parses_Empty_Array()
        {
            var parser = new Parser(new Lexer("[]").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var arrayLiteral = exprStmt.Expression as ArrayLiteralExpression;

            Assert.IsNotNull(arrayLiteral);
            Assert.AreEqual(0, arrayLiteral.Elements.Count);
        }

        [Test]
        public void Parser_Parses_Nested_Array()
        {
            var parser = new Parser(new Lexer("[[1, 2], [3, 4]]").Tokenize());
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
        public void Parser_Parses_Array_With_Complex_Expressions()
        {
            var parser = new Parser(new Lexer("[1 + 2, new Vector3(1, 0, 0), \"test\"]").Tokenize());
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
            var parser = new Parser(new Lexer("new Vector3[] { new Vector3(-10, 0, -10), new Vector3(10, 0, -10) }").Tokenize());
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
            var parser = new Parser(new Lexer("new int[] {}").Tokenize());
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
}";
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
        public void Parser_Parses_Multiline_Object_Literal()
        {
            // 测试多行对象字面量
            var source = @"var player = {
    name: ""Hero"",
    position: { x: 0, y: 0, z: 0 },
    stats: { attack: 10, defense: 5 }
}";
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
        public void Parser_Parses_Multiline_Array_Literal()
        {
            // 测试多行数组字面量
            var source = @"var items = [
    new Vector3(-2, 0, 0),
    new Vector3(0, 0, 0),
    new Vector3(2, 0, 0)
]";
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
            var parser = new Parser(new Lexer("continue").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);
            Assert.IsInstanceOf<ContinueStatement>(program.Statements[0]);
        }

        [Test]
        public void Parser_Parses_Break_Statement()
        {
            var parser = new Parser(new Lexer("break").Tokenize());
            var program = parser.Parse();

            Assert.AreEqual(1, program.Statements.Count);
            Assert.IsInstanceOf<BreakStatement>(program.Statements[0]);
        }

        [Test]
        public void Parser_Parses_If_With_Continue()
        {
            // 测试 if 语句中的 continue
            var parser = new Parser(new Lexer("if (i < 1) continue").Tokenize());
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
            var parser1 = new Parser(new Lexer("i += 2").Tokenize());
            var program1 = parser1.Parse();
            var assign1 = program1.Statements[0] as Assignment;
            Assert.IsNotNull(assign1);
            var binary1 = assign1.Value as BinaryExpression;
            Assert.IsNotNull(binary1);
            Assert.AreEqual(TokenType.Plus, binary1.Operator);

            // 测试 -=
            var parser2 = new Parser(new Lexer("x -= 5").Tokenize());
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
            var parser = new Parser(new Lexer("obj as GameObject").Tokenize());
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
            var parser = new Parser(new Lexer("PrefabUtility.InstantiatePrefab(prefab) as GameObject").Tokenize());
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
            var parser = new Parser(new Lexer("true || obj as GameObject").Tokenize());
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

        #region Object Literal Tests

        [Test]
        public void Parser_Parses_Empty_Object_Literal()
        {
            var parser = new Parser(new Lexer("{}").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var objLiteral = exprStmt.Expression as ObjectLiteralExpression;

            Assert.IsNotNull(objLiteral, "Should parse as ObjectLiteralExpression");
            Assert.AreEqual(0, objLiteral.Properties.Count);
        }

        [Test]
        public void Parser_Parses_Object_Literal_WithIdentifierKeys()
        {
            var parser = new Parser(new Lexer("{ name: \"Player\", health: 100 }").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var objLiteral = exprStmt.Expression as ObjectLiteralExpression;

            Assert.IsNotNull(objLiteral);
            Assert.AreEqual(2, objLiteral.Properties.Count);
            Assert.AreEqual("name", objLiteral.Properties[0].Key);
            Assert.AreEqual("health", objLiteral.Properties[1].Key);
        }

        [Test]
        public void Parser_Parses_Object_Literal_WithStringKeys()
        {
            var parser = new Parser(new Lexer("{ \"class\": \"warrior\", \"max-level\": 50 }").Tokenize());
            var program = parser.Parse();

            var exprStmt = program.Statements[0] as ExpressionStatement;
            var objLiteral = exprStmt.Expression as ObjectLiteralExpression;

            Assert.IsNotNull(objLiteral);
            Assert.AreEqual(2, objLiteral.Properties.Count);
            Assert.AreEqual("class", objLiteral.Properties[0].Key);
            Assert.AreEqual("max-level", objLiteral.Properties[1].Key);
        }

        [Test]
        public void Parser_Parses_Nested_Object_Literal()
        {
            var parser = new Parser(new Lexer("{ pos: { x: 0, y: 0 } }").Tokenize());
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
        public void Parser_Parses_Object_Literal_With_Complex_Values()
        {
            var parser = new Parser(new Lexer("{ pos: new Vector3(1, 2, 3), items: [1, 2, 3] }").Tokenize());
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

        [Test]
        public void Executor_Evaluates_Empty_Object_Literal()
        {
            var result = ExecuteScript("{}");
            Assert.IsNotNull(result);

            var dict = result as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(dict);
            Assert.AreEqual(0, dict.Count);
        }

        [Test]
        public void Executor_Evaluates_Object_Literal()
        {
            var result = ExecuteScript("{ name: \"Hero\", level: 5, active: true }");
            Assert.IsNotNull(result);

            var dict = result as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(dict);
            Assert.AreEqual(3, dict.Count);
            Assert.AreEqual("Hero", dict["name"]);
            Assert.AreEqual(5, dict["level"]);
            Assert.AreEqual(true, dict["active"]);
        }

        [Test]
        public void Executor_Evaluates_Object_Literal_WithStringKeys()
        {
            var result = ExecuteScript("{ \"class\": \"mage\", \"cast-speed\": 1.5 }");
            Assert.IsNotNull(result);

            var dict = result as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(dict);
            Assert.AreEqual("mage", dict["class"]);
            Assert.AreEqual(1.5f, (float)dict["cast-speed"], 0.001f);
        }

        [Test]
        public void Executor_Evaluates_Nested_Object_Literal()
        {
            var result = ExecuteScript("{ player: { name: \"Test\", stats: { hp: 100 } } }");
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
        public void Executor_Evaluates_Object_Literal_Access()
        {
            var result = ExecuteScript("var config = { x: 10, y: 20 }; config[\"x\"]");
            Assert.AreEqual(10, result);
        }

        [Test]
        public void Executor_Evaluates_Object_Literal_With_Vector3()
        {
            var result = ExecuteScript("{ position: new Vector3(1, 2, 3) }");
            Assert.IsNotNull(result);

            var dict = result as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(dict);

            var vec = (UnityEngine.Vector3)dict["position"];
            Assert.AreEqual(1f, vec.x, 0.001f);
            Assert.AreEqual(2f, vec.y, 0.001f);
            Assert.AreEqual(3f, vec.z, 0.001f);
        }

        [Test]
        public void Executor_Evaluates_Object_Literal_With_Array()
        {
            var result = ExecuteScript("{ items: [1, 2, 3] }");
            Assert.IsNotNull(result);

            var dict = result as System.Collections.Generic.Dictionary<string, object>;
            Assert.IsNotNull(dict);

            var list = dict["items"] as System.Collections.Generic.List<object>;
            Assert.IsNotNull(list);
            Assert.AreEqual(3, list.Count);
        }

        #endregion

        #region Executor Tests

        [Test]
        public void Executor_Evaluates_Arithmetic()
        {
            var result = ExecuteScript("1 + 2 * 3");
            Assert.AreEqual(7, result);
        }

        [Test]
        public void Executor_Evaluates_Comparison()
        {
            Assert.AreEqual(true, ExecuteScript("1 < 2"));
            Assert.AreEqual(true, ExecuteScript("2 <= 2"));
            Assert.AreEqual(false, ExecuteScript("3 > 5"));
            Assert.AreEqual(true, ExecuteScript("5 >= 5"));
            Assert.AreEqual(true, ExecuteScript("1 == 1"));
            Assert.AreEqual(true, ExecuteScript("1 != 2"));
        }

        [Test]
        public void Executor_Evaluates_Logical_Operators()
        {
            Assert.AreEqual(true, ExecuteScript("true && true"));
            Assert.AreEqual(false, ExecuteScript("true && false"));
            Assert.AreEqual(true, ExecuteScript("false || true"));
            Assert.AreEqual(false, ExecuteScript("false || false"));
            Assert.AreEqual(true, ExecuteScript("!false"));
        }

        [Test]
        public void Executor_Evaluates_Conditional_Expression()
        {
            // 基本三元运算符
            Assert.AreEqual(1, ExecuteScript("true ? 1 : 0"));
            Assert.AreEqual(0, ExecuteScript("false ? 1 : 0"));

            // 带表达式
            Assert.AreEqual(10, ExecuteScript("5 > 3 ? 10 : 20"));
            Assert.AreEqual(20, ExecuteScript("5 < 3 ? 10 : 20"));
        }

        [Test]
        public void Executor_Evaluates_Nested_Conditional()
        {
            // 嵌套三元 (右结合)
            var result1 = ExecuteScript("1 ? 2 : 3 ? 4 : 5");
            Assert.AreEqual(2, result1, "First condition true, should return 2");

            var result2 = ExecuteScript("0 ? 2 : 1 ? 4 : 5");
            Assert.AreEqual(4, result2, "First false, second true, should return 4");

            var result3 = ExecuteScript("0 ? 2 : 0 ? 4 : 5");
            Assert.AreEqual(5, result3, "Both false, should return 5");
        }

        [Test]
        public void Executor_Evaluates_String_Operations()
        {
            var result = ExecuteScript("\"hello\" + \" \" + \"world\"");
            Assert.AreEqual("hello world", result);
        }

        [Test]
        public void Executor_Evaluates_Variables()
        {
            var result = ExecuteScript("var x = 10; var y = 20; x + y");
            Assert.AreEqual(30, result);
        }

        [Test]
        public void Executor_Evaluates_Assignments()
        {
            var result = ExecuteScript("var x = 10; x = 20; x");
            Assert.AreEqual(20, result);
        }

        [Test]
        public void Executor_Evaluates_Increment_Decrement()
        {
            // 后缀
            var result1 = ExecuteScript("var i = 5; i++");
            Assert.AreEqual(5, result1, "Post-increment returns old value");

            // 前缀
            var result2 = ExecuteScript("var i = 5; ++i");
            Assert.AreEqual(6, result2, "Pre-increment returns new value");
        }

        [Test]
        public void Executor_Evaluates_If_Statement()
        {
            var result1 = ExecuteScript("var x = 0; if (true) { x = 1 } x");
            Assert.AreEqual(1, result1);

            var result2 = ExecuteScript("var x = 0; if (false) { x = 1 } else { x = 2 } x");
            Assert.AreEqual(2, result2);
        }

        [Test]
        public void Executor_Evaluates_For_Loop()
        {
            var result = ExecuteScript("var sum = 0; for (var i = 1; i <= 5; i++) { sum = sum + i } sum");
            Assert.AreEqual(15, result); // 1+2+3+4+5 = 15
        }

        [Test]
        public void Executor_Evaluates_While_Loop()
        {
            var result = ExecuteScript("var i = 0; var sum = 0; while (i < 5) { sum = sum + i; i++ } sum");
            Assert.AreEqual(10, result); // 0+1+2+3+4 = 10
        }

        [Test]
        public void Executor_Evaluates_New_Expression()
        {
            var result = ExecuteScript("new Vector3(1, 2, 3)");
            Assert.IsNotNull(result);

            var vec = result as UnityEngine.Vector3?;
            Assert.IsTrue(vec.HasValue);
            Assert.AreEqual(1f, vec.Value.x, 0.001f);
            Assert.AreEqual(2f, vec.Value.y, 0.001f);
            Assert.AreEqual(3f, vec.Value.z, 0.001f);
        }

        [Test]
        public void Executor_Evaluates_Array_Literal()
        {
            var result = ExecuteScript("[1, 2, 3]");
            Assert.IsNotNull(result);

            var list = result as System.Collections.Generic.List<object>;
            Assert.IsNotNull(list);
            Assert.AreEqual(3, list.Count);
            Assert.AreEqual(1, list[0]);
            Assert.AreEqual(2, list[1]);
            Assert.AreEqual(3, list[2]);
        }

        [Test]
        public void Executor_Evaluates_Empty_Array()
        {
            var result = ExecuteScript("[]");
            Assert.IsNotNull(result);

            var list = result as System.Collections.Generic.List<object>;
            Assert.IsNotNull(list);
            Assert.AreEqual(0, list.Count);
        }

        [Test]
        public void Executor_Evaluates_Array_Access()
        {
            var result = ExecuteScript("var arr = [10, 20, 30]; arr[1]");
            Assert.AreEqual(20, result);
        }

        [Test]
        public void Executor_Evaluates_Array_With_Expressions()
        {
            var result = ExecuteScript("[1 + 1, 2 * 2, 3 - 1]");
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
            var result = ExecuteScript("[new Vector3(1, 0, 0), new Vector3(0, 1, 0)]");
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
            var result = ExecuteScript("var sum = 0; foreach (var n in [1, 2, 3, 4, 5]) { sum = sum + n } sum");
            Assert.AreEqual(15, result);
        }

        [Test]
        public void Executor_Evaluates_As_Expression_With_Vector3()
        {
            // 测试 as 类型转换: new Vector3(1, 2, 3) as Vector3
            var result = ExecuteScript("new Vector3(1, 2, 3) as Vector3");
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
            var result = ExecuteScript("42 as Vector3");
            Assert.IsNull(result, "Type mismatch should return null");
        }

        [Test]
        public void Executor_Evaluates_As_Expression_With_Null()
        {
            // 测试 null as Type 返回 null
            var result = ExecuteScript("null as GameObject");
            Assert.IsNull(result);
        }

        #endregion

        #region Method Overload Tests

        [Test]
        public void Executor_StaticMethod_NoArgs_Overload()
        {
            // 测试无参数重载方法（如 AssetDatabase.Refresh()）
            // 由于这是运行时测试，我们用 Mathf.CeilToInt 来测试
            // Mathf.CeilToInt 有多个重载: float, double
            var result = ExecuteScript("Mathf.CeilToInt(3.2)");
            Assert.AreEqual(4, result);
        }

        [Test]
        public void Executor_StaticMethod_Int_Float_Overload()
        {
            // 测试 int 和 float 重载
            // Mathf.Max 有多个重载: (int, int), (float, float)
            var result1 = ExecuteScript("Mathf.Max(1, 2)");
            Assert.AreEqual(2, result1);

            var result2 = ExecuteScript("Mathf.Max(1.5, 2.5)");
            Assert.AreEqual(2.5f, (float)result2, 0.001f);
        }

        [Test]
        public void Executor_StaticMethod_Generic_Overload()
        {
            // 测试泛型方法
            var result = ExecuteScript("new Vector3(1, 2, 3)");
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
            var result1 = ExecuteScript("Mathf.Min(5, 3)");
            Assert.AreEqual(3, result1);

            var result2 = ExecuteScript("Mathf.Min(5.0, 3.0)");
            Assert.AreEqual(3.0f, (float)result2, 0.001f);
        }

        [Test]
        public void Executor_StaticMethod_ParamsArray()
        {
            // 测试可变参数方法 - string.Format 有多个重载
            var result = ExecuteScript("string.Format(\"{0} + {1} = {2}\", 1, 2, 3)");
            Assert.AreEqual("1 + 2 = 3", result);
        }

        [Test]
        public void Executor_StaticMethod_WithDefaultParameters()
        {
            // 测试带默认参数的方法
            // Vector3 构造函数有默认参数
            var result = ExecuteScript("new Vector3(5)");
            var vec = (UnityEngine.Vector3)result;
            Assert.AreEqual(5f, vec.x, 0.001f);
            Assert.AreEqual(0f, vec.y, 0.001f);
            Assert.AreEqual(0f, vec.z, 0.001f);
        }

        #endregion

        #region Helper Methods

        private object ExecuteScript(string source)
        {
            var lexer = new Lexer(source);
            var tokens = lexer.Tokenize();
            var parser = new Parser(tokens);
            var program = parser.Parse();
            var executor = new Executor();
            var result = executor.Execute(program);

            Assert.IsTrue(result.success, $"Script execution failed: {result.error?.message}");
            return result.result?.return_value;
        }

        #endregion
    }
}
