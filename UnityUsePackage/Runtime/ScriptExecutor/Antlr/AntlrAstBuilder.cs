#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Antlr4.Runtime;
using Antlr4.Runtime.Tree;
using UnityUse.ScriptExecutor;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Antlr.Gen;
using AstProgram = UnityUse.ScriptExecutor.Ast.Program;

namespace UnityUse.ScriptExecutor.Antlr
{
    /// <summary>
    /// Converts the ANTLR parse tree into the existing UCMD AST node types
    /// (UnityUse.ScriptExecutor.Ast), reproducing the legacy parser's field
    /// values and line/column semantics exactly.
    ///
    /// Position rules (mirroring the legacy recursive-descent parser):
    ///  - Literals / identifiers / new-expressions / statements: first token.
    ///  - Binary / unary / prefix-inc / conditional / as: LAST token of the
    ///    right operand (legacy uses Previous() after parsing the right side).
    ///  - Member access / method call / indexer / assignment: the target node's
    ///    own Line/Column (legacy copies expr.Line/expr.Column).
    ///  - Cast: the '(' token. Parenthesized: the inner node's Line/Column.
    ///  - Postfix ++/--: the operator token. Compound-assign desugared
    ///    BinaryExpression: the target node's Line/Column (NOT right-end).
    ///  - Interpolation-hole expressions: remapped to legacy sub-lexer
    ///    coordinates (line = interpStartLine + (line - holeStartLine),
    ///    column = column within the trimmed hole source).
    /// </summary>
    internal sealed class AntlrAstBuilder : UcmdParserBaseVisitor<object?>
    {
        private readonly CommonTokenStream _tokens;
        private readonly string _source;
        private readonly int[] _lineStarts; // char offset of each 1-based line start
        private readonly List<AntlrParseError> _errors;
        // INTERP_END token index -> matching INTERP_START token index. Legacy
        // gives every token of an interpolated string the position of the '$',
        // so positions derived from an expression's last token must map back.
        private readonly Dictionary<int, int> _interpEndToStart = new Dictionary<int, int>();

        // Active interpolation-hole coordinate remaps (nested interpolations stack).
        private readonly Stack<InterpRemap> _remaps = new Stack<InterpRemap>();

        private readonly struct InterpRemap
        {
            public readonly int StartLine; // legacy line of the opening $"
            public readonly int L0;        // natural line of first non-ws char of the hole
            public readonly int C0;        // natural 1-based column of that char
            public InterpRemap(int startLine, int l0, int c0) { StartLine = startLine; L0 = l0; C0 = c0; }
        }

        public AntlrAstBuilder(CommonTokenStream tokens, string source, List<AntlrParseError> errors)
        {
            _tokens = tokens;
            _source = source;
            _errors = errors;

            var starts = new List<int> { 0 };
            for (int i = 0; i < source.Length; i++)
            {
                if (source[i] == '\n') starts.Add(i + 1);
            }
            _lineStarts = starts.ToArray();

            _tokens.Fill();
            var interpStack = new Stack<int>();
            for (int i = 0; i < _tokens.Size; i++)
            {
                var type = _tokens.Get(i).Type;
                if (type == UcmdParser.INTERP_START) interpStack.Push(i);
                else if (type == UcmdParser.INTERP_END && interpStack.Count > 0) _interpEndToStart[i] = interpStack.Pop();
            }
        }

        public AstProgram BuildProgram(UcmdParser.ProgramContext ctx)
        {
            var program = new AstProgram(); // Line/Column stay 0, like the legacy parser
            foreach (var stmtCtx in ctx.statement())
            {
                var stmt = (Statement?)Visit(stmtCtx);
                if (stmt != null) program.Statements.Add(stmt);
            }
            return program;
        }

        // ============================ positions ============================

        private (int line, int col) Pos(IToken t)
        {
            if (_remaps.Count > 0)
            {
                var r = _remaps.Peek();
                int line = r.StartLine + (t.Line - r.L0);
                int col = t.Line == r.L0 ? (t.Column + 1) - r.C0 + 1 : t.Column + 1;
                return (line, col);
            }
            return (t.Line, t.Column + 1);
        }

        private (int line, int col) Start(ParserRuleContext ctx) => Pos(ctx.Start);

        private (int line, int col) Stop(ParserRuleContext ctx) => Pos(EffectiveStop(ctx));

        /// <summary>
        /// The token the legacy parser would consider the last token of this
        /// context: INTERP_END maps back to the matching INTERP_START (all of an
        /// interpolated string's legacy tokens carry the '$' position).
        /// </summary>
        private IToken EffectiveStop(ParserRuleContext ctx)
        {
            var stop = ctx.Stop;
            if (stop.Type == UcmdParser.INTERP_END && _interpEndToStart.TryGetValue(stop.TokenIndex, out var startIndex))
            {
                return _tokens.Get(startIndex);
            }
            return stop;
        }

        private void SetPos(AstNode node, (int line, int col) pos)
        {
            node.Line = pos.line;
            node.Column = pos.col;
        }

        /// <summary>Natural (un-remapped) line/column of a char index in the source.</summary>
        private (int line, int col) LineColOfIndex(int index)
        {
            int lo = 0, hi = _lineStarts.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (_lineStarts[mid] <= index) lo = mid; else hi = mid - 1;
            }
            return (lo + 1, index - _lineStarts[lo] + 1);
        }

        // ============================ errors ============================

        private void AddError(int line, int col, string message, bool legacyPrefix = true)
        {
            _errors.Add(new AntlrParseError
            {
                Line = line,
                Column = col,
                Message = legacyPrefix ? $"Line {line}, Column {col}: {message}" : message
            });
        }

        // ============================ statements ============================

        public override object? VisitFuncDeclStatement(UcmdParser.FuncDeclStatementContext context)
            => VisitFunctionDeclaration(context.functionDeclaration());

        public override object? VisitFunctionDeclaration(UcmdParser.FunctionDeclarationContext context)
        {
            var parameters = new List<FunctionParameter>();
            var paramList = context.parameterList();
            if (paramList is UcmdParser.TypedParametersContext typed)
            {
                foreach (var p in typed.typedParameter())
                {
                    parameters.Add(new FunctionParameter
                    {
                        Name = p.IDENTIFIER().GetText(),
                        // 数组后缀（DEF-11 单级 → 2026-11 jagged 多级）：由本层拼回——
                        // BuildParameterTypeName 只产出 parameterTypeName（共用规则，
                        // typeof/catch 也在用），[] 挂在 typedParameter 层，按对数显式拼接
                        TypeName = BuildParameterTypeName(p.parameterTypeName()) + BracketPairs(p.LBRACKET().Length)
                    });
                }
            }
            else if (paramList is UcmdParser.UntypedParametersContext untyped)
            {
                foreach (var id in untyped.IDENTIFIER())
                {
                    parameters.Add(new FunctionParameter { Name = id.GetText(), TypeName = null });
                }
            }

            // 2026-10 批次二：`function <type> Name(...)` 形态——GetText() 无空格拼接
            // （"functionfloat"），剥掉 function 前缀取真实返回类型；裸 function 保持原样
            var returnTypeName = context.returnType().GetText();
            if (returnTypeName.Length > 8 && returnTypeName.StartsWith("function"))
                returnTypeName = returnTypeName.Substring(8);

            var decl = new FunctionDeclaration
            {
                ReturnTypeName = returnTypeName,
                Name = context.IDENTIFIER().GetText(),
                Parameters = parameters,
                Body = (BlockStatement)VisitBlock(context.block())!
            };
            SetPos(decl, Start(context));
            return decl;
        }

        // [] 对拼接（2026-11 jagged 批次）：必须逐对 "[]"——new string('[', n) +
        // new string(']', n) 会产出 "[[]]"（全开再全合，头less 实测踩过），解析层不认。
        private static string BracketPairs(int n)
        {
            if (n <= 0) return "";
            var sb = new System.Text.StringBuilder(n * 2);
            for (int i = 0; i < n; i++) sb.Append("[]");
            return sb.ToString();
        }

        private string BuildParameterTypeName(UcmdParser.ParameterTypeNameContext ctx)
        {
            // Children: (builtinType | VOID | IDENTIFIER) genericParamArgs?
            //           (DOT IDENTIFIER genericParamArgs?)*
            // Legacy concatenates raw token text (dots without spaces).
            var sb = new System.Text.StringBuilder();
            foreach (var child in ctx.children)
            {
                if (child is UcmdParser.GenericParamArgsContext g)
                {
                    sb.Append(BuildGenericParamArgs(g));
                }
                else
                {
                    // terminals (IDENTIFIER, VOID, DOT) and BuiltinTypeContext alike:
                    // GetText() concatenates token text without whitespace
                    sb.Append(child.GetText());
                }
            }
            return sb.ToString();
        }

        private string BuildGenericParamArgs(UcmdParser.GenericParamArgsContext ctx)
        {
            var parts = new List<string>();
            foreach (var arg in ctx.genericParamArg())
            {
                parts.Add(BuildGenericParamArg(arg));
            }
            return "<" + string.Join(", ", parts) + ">";
        }

        private string BuildGenericParamArg(UcmdParser.GenericParamArgContext ctx)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var child in ctx.children)
            {
                if (child is UcmdParser.GenericParamArgsContext g) sb.Append(BuildGenericParamArgs(g));
                else sb.Append(child.GetText());
            }
            return sb.ToString();
        }

        public override object? VisitVarDeclStatement(UcmdParser.VarDeclStatementContext context)
            => BuildVarDeclaration(context.varDeclaration());

        public override object? VisitVarDeclaration(UcmdParser.VarDeclarationContext context)
            => BuildVarDeclaration(context);

        private object BuildVarDeclaration(UcmdParser.VarDeclarationContext context)
        {
            // 类型文本：VAR → null（推断）；declaredVarType 完整文本（含泛型参数与 [] 后缀）
            string? typeName;
            var dvt = context.declaredVarType();
            if (dvt.VAR() != null)
                typeName = null;
            else
                typeName = dvt.GetText();

            var declarators = context.varDeclarator();
            var decls = new List<VarDeclaration>(declarators.Length);
            foreach (var declarator in declarators)
            {
                Expression? initializer = null;
                var initCtx = declarator.expression();
                if (initCtx != null)
                {
                    initializer = (Expression?)Visit(initCtx);
                }
                else if (declarator.arrayInitializerShorthand() != null)
                {
                    // T[] x = { e1, e2 }; —— 映射为与 new T[] { e1, e2 } 等价的 NewArrayExpression。
                    // 非数组声明类型（含 var）在此定向报错，而不是让 '{' 落到语法层报
                    // "Unexpected token: '{' (expected an expression)"。
                    var shorthand = declarator.arrayInitializerShorthand();
                    if (typeName == null || !typeName.EndsWith("[]"))
                    {
                        var (errLine, errCol) = Pos(declarator.IDENTIFIER().Symbol);
                        if (typeName == null)
                        {
                            // var + {...}：C# 同样禁止隐式类型的数组初始化器（CS0820）
                            AddError(errLine, errCol,
                                $"Array initializer '{{ ... }}' requires an explicit array type — 'var' cannot infer it (C# rejects this too). " +
                                $"Write 'T[] {declarator.IDENTIFIER().GetText()} = {{ ... }}' or use 'new T[] {{ ... }}'",
                                legacyPrefix: false);
                        }
                        else if (typeName.Contains("<"))
                        {
                            // 泛型集合类型（List<int> x = {...}）：C# 同禁（CS0622）。机械建议
                            // '{type}[]' 会产出 List<int>[]（List 数组）怪胎（NU-10 残留，
                            // 2026-11-20）；正路是集合初始化器——UCMD 已支持（实测）
                            AddError(errLine, errCol,
                                $"'{{ ... }}' array initializers only apply to array declarations — '{typeName} {declarator.IDENTIFIER().GetText()} = {{ ... }}' is rejected by C# as well (CS0622). " +
                                $"For a collection write '{typeName} {declarator.IDENTIFIER().GetText()} = new {typeName}() {{ ... }}' (collection initializer, supported)",
                                legacyPrefix: false);
                        }
                        else
                        {
                            // 非数组非泛型（int y = {...}）：意图多半是元素数组——数组后缀建议仍是对的
                            AddError(errLine, errCol,
                                $"Array initializer '{{ ... }}' requires an array type declaration; write '{typeName}[] {declarator.IDENTIFIER().GetText()} = {{ ... }}' or use 'new {typeName}[] {{ ... }}'",
                                legacyPrefix: false);
                        }
                    }
                    else
                    {
                        var arr = new NewArrayExpression
                        {
                            ElementTypeName = typeName.Substring(0, typeName.Length - 2),
                            SizeExpression = null
                        };
                        SetPos(arr, Start(shorthand));
                        var elems = shorthand.expressionList();
                        if (elems != null)
                        {
                            foreach (var e in elems.expression()) arr.Initializers.Add((Expression)Visit(e)!);
                        }
                        initializer = arr;
                    }
                }

                var decl = new VarDeclaration
                {
                    TypeName = typeName,
                    Name = declarator.IDENTIFIER().GetText(),
                    Initializer = initializer
                };
                SetPos(decl, Start(context));
                decls.Add(decl);
            }

            // 单变量：直接返回 VarDeclaration（保持现有行为/AST 形态不变）
            if (decls.Count == 1) return decls[0];

            // 多变量（var a = 1, b = 2;）：返回 MultiVarDeclaration——不能用 BlockStatement 包裹
            //（ExecuteBlock 会开作用域，声明随块结束销毁）。逐个声明于当前作用域，与 C# 一致。
            var multi = new MultiVarDeclaration();
            multi.Declarations.AddRange(decls);
            SetPos(multi, Start(context));
            return multi;
        }

        public override object? VisitExplicitVarDeclStatement(UcmdParser.ExplicitVarDeclStatementContext context)
        {
            var ctx = context.explicitTypeDeclaration();
            Expression? initializer = null;
            var initCtx = ctx.expression();
            if (initCtx != null)
            {
                initializer = (Expression?)Visit(initCtx);
            }

            var decl = new VarDeclaration
            {
                TypeName = ctx.IDENTIFIER(0).GetText(),
                Name = ctx.IDENTIFIER(1).GetText(),
                Initializer = initializer
            };
            SetPos(decl, Start(ctx));
            return decl;
        }

        public override object? VisitUsingStmt(UcmdParser.UsingStmtContext context)
        {
            var ctx = context.usingStatement();

            // 资源形态（2026-10）：using (var x = f()) { ... } / using (expr) { ... }
            // ——C# 编辑器惯用法底座（ChangeCheckScope/DisabledScope 等 IDisposable 块）
            // 备选标签生成子上下文类：按实例类型分派
            if (ctx is UcmdParser.UsingResourceStmtContext resourceCtx)
            {
                var resStmt = new UsingResourceStatement
                {
                    Block = (BlockStatement)VisitBlock(resourceCtx.block())!
                };
                var res = resourceCtx.usingResource();
                var varDecls = res.usingVarDeclarators();
                if (varDecls != null)
                {
                    var dvt = varDecls.declaredVarType();
                    var declarator = varDecls.varDeclarator();
                    var decl = new VarDeclaration
                    {
                        Name = declarator.IDENTIFIER().GetText(),
                        TypeName = dvt.VAR() != null ? null : dvt.GetText()
                    };
                    if (declarator.expression() != null)
                        decl.Initializer = (Expression)Visit(declarator.expression())!;
                    SetPos(decl, Start(varDecls));
                    resStmt.VariableDeclaration = decl;
                }
                else
                {
                    resStmt.Resource = (Expression)Visit(res.expression())!;
                }
                SetPos(resStmt, Start(resourceCtx));
                return resStmt;
            }

            // 指令形态：using Namespace;（dottedIdentifier 子上下文）
            var directiveCtx = (UcmdParser.UsingDirectiveContext)ctx;
            // dottedIdentifier: IDENTIFIER (DOT IDENTIFIER)* DOT?  -- trailing dot dropped by legacy
            var sb = new System.Text.StringBuilder();
            sb.Append(directiveCtx.dottedIdentifier().IDENTIFIER(0).GetText());
            var dots = directiveCtx.dottedIdentifier().DOT();
            var idents = directiveCtx.dottedIdentifier().IDENTIFIER();
            for (int i = 0; i < dots.Length && i + 1 < idents.Length; i++)
            {
                sb.Append('.').Append(idents[i + 1].GetText());
            }
            var stmt = new UsingStatement { Namespace = sb.ToString() };
            SetPos(stmt, Start(ctx));
            return stmt;
        }

        public override object? VisitIfStmt(UcmdParser.IfStmtContext context)
        {
            var ctx = context.ifStatement();
            var stmt = new IfStatement
            {
                Condition = (Expression)Visit(ctx.expression())!,
                ThenBranch = (Statement)Visit(ctx.controlFlowBody(0))!,
                ElseBranch = ctx.ELSE() != null ? (Statement?)Visit(ctx.controlFlowBody(1)) : null
            };
            SetPos(stmt, Start(ctx));
            return stmt;
        }

        public override object? VisitControlFlowBody(UcmdParser.ControlFlowBodyContext context)
            => Visit(context.GetChild(0));

        public override object? VisitForStmt(UcmdParser.ForStmtContext context)
        {
            var ctx = context.forStatement();

            Statement? initializer = null;
            var initCtx = ctx.forInit();
            if (initCtx is UcmdParser.ForVarDeclInitContext varInit)
            {
                initializer = BuildForVarDecl(varInit.forVarDecl());
            }
            else if (initCtx is UcmdParser.ForExprInitContext exprInit)
            {
                initializer = BuildExpressionOrAssignment(exprInit.expression(0), exprInit.compoundAssignOp(), exprInit.expression().Length > 1 ? exprInit.expression(1) : null);
            }
            // ForEmptyInitContext -> null

            Expression? condition = null;
            var condExpr = ctx.forCond().expression();
            if (condExpr != null) condition = (Expression)Visit(condExpr)!;

            Statement? iterator = null;
            var iterExprs = ctx.forIter().expression();
            if (iterExprs.Length > 0)
            {
                iterator = BuildExpressionOrAssignment(iterExprs[0], ctx.forIter().compoundAssignOp(), iterExprs.Length > 1 ? iterExprs[1] : null);
            }

            var stmt = new ForStatement
            {
                Initializer = initializer,
                Condition = condition,
                Iterator = iterator,
                Body = (Statement)Visit(ctx.controlFlowBody())!
            };
            SetPos(stmt, Start(ctx));
            return stmt;
        }

        private VarDeclaration BuildForVarDecl(UcmdParser.ForVarDeclContext ctx)
        {
            var typeTok = ctx.Start;
            string? typeName = typeTok.Type == UcmdParser.VAR ? null : typeTok.Text;

            Expression? initializer = null;
            var initCtx = ctx.expression();
            if (initCtx != null)
            {
                initializer = (Expression?)Visit(initCtx);
            }

            var decl = new VarDeclaration
            {
                TypeName = typeName,
                Name = ctx.IDENTIFIER().GetText(),
                Initializer = initializer
            };
            SetPos(decl, Start(ctx));
            return decl;
        }

        public override object? VisitForeachStmt(UcmdParser.ForeachStmtContext context)
        {
            var ctx = context.foreachStatement();
            string? typeName = null;
            var ptn = ctx.parameterTypeName();
            if (ptn != null)
            {
                // 数组后缀（2026-11 jagged 批次）：foreach (int[] row in ...) / 多级 [][]——
                // [] 挂在 foreachStatement 层，手工拼回（同 typedParameter 手法）
                int pairs = ctx.LBRACKET().Length;
                typeName = BuildParameterTypeName(ptn) + BracketPairs(pairs);
            }

            var stmt = new ForEachStatement
            {
                TypeName = typeName,
                VariableName = ctx.IDENTIFIER().GetText(),
                Iterable = (Expression)Visit(ctx.expression())!,
                Body = (Statement)Visit(ctx.controlFlowBody())!
            };
            SetPos(stmt, Start(ctx));
            return stmt;
        }

        public override object? VisitWhileStmt(UcmdParser.WhileStmtContext context)
        {
            var ctx = context.whileStatement();
            var stmt = new WhileStatement
            {
                Condition = (Expression)Visit(ctx.expression())!,
                Body = (Statement)Visit(ctx.controlFlowBody())!
            };
            SetPos(stmt, Start(ctx));
            return stmt;
        }

        // switch（2026-10）：节（多标签 + 语句列表）→ SwitchSection；语句列表包成 BlockStatement
        // （每节独立作用域）；case 表达式完整进 AST（执行期求值对比——解释器天然支持
        // 非常量 case，比 C# 的常量限制更宽松）。节尾语义（半严格，2026-10 同批次收紧）：
        // 非末节必须显式 break/return/throw/continue 收尾（解析期校验，见下方），末节隐式退出
        // do-while（2026-10）：先体后条件（至少执行一次）
        public override object? VisitDoStmt(UcmdParser.DoStmtContext context)
        {
            var ctx = context.doStatement();
            var stmt = new DoWhileStatement
            {
                Condition = (Expression)Visit(ctx.expression())!,
                Body = (Statement)Visit(ctx.controlFlowBody())!
            };
            SetPos(stmt, Start(ctx));
            return stmt;
        }

        public override object? VisitSwitchStmt(UcmdParser.SwitchStmtContext context)
        {
            var ctx = context.switchStatement();
            var stmt = new SwitchStatement
            {
                Value = (Expression)Visit(ctx.expression())!
            };
            foreach (var sectionCtx in ctx.switchSection())
            {
                var section = new SwitchSection();
                SetPos(section, Start(sectionCtx));
                foreach (var labelCtx in sectionCtx.switchLabel())
                {
                    var label = new SwitchCaseLabel();
                    if (labelCtx.DEFAULT() != null)
                    {
                        label.CaseValue = null;  // default:
                    }
                    else if (labelCtx.switchTypePattern() != null)
                    {
                        // 类型模式标签（2026-10）：case Light l: / case int i when i > 0:
                        var pat = labelCtx.switchTypePattern();
                        label.PatternTypeName = BuildIsTypeName(pat.isTypeName());
                        label.PatternBindingName = pat.IDENTIFIER().GetText();
                        if (pat.whenClause() != null)
                            label.WhenCondition = (Expression)Visit(pat.whenClause().expression())!;
                    }
                    else
                    {
                        label.CaseValue = (Expression)Visit(labelCtx.expression())!;
                    }
                    SetPos(label, Start(labelCtx));
                    section.Labels.Add(label);
                }
                var block = new BlockStatement();
                SetPos(block, Start(sectionCtx));
                foreach (var st in sectionCtx.statement())
                {
                    var child = Visit(st);
                    if (child is Statement s) block.Statements.Add(s);
                }
                section.Block = block;
                stmt.Sections.Add(section);
            }

            // 非末节强制显式终结符（2026-10 半严格批次）：C 风格级联写法
            // （case 3: A(); case 2: B();）此前静默少执行——每节隐式退出、无任何报错，
            // 而 C# 里同样的代码是编译错误。现在非末节必须以 break/return/throw/continue
            // 收尾（尾部块解包一层）；末节保持宽容（穿透无处可去，隐式退出无害）
            for (int i = 0; i < stmt.Sections.Count - 1; i++)
            {
                var last = LastEffectiveStatement(stmt.Sections[i].Block);
                if (last != null && !IsExplicitTerminator(last))
                {
                    AddError(last.Line, last.Column,
                        "switch section must end with 'break;' (or return/throw/continue) — UCMD has no " +
                        "fallthrough: this section exits implicitly and the next case never runs, silently " +
                        "doing LESS than the C-style cascade you may have intended. Add 'break;', or " +
                        "restructure cascade logic as explicit per-case function calls. " +
                        "(Implicit exit is allowed only for the LAST section.)");
                }
            }

            SetPos(stmt, Start(ctx));
            return stmt;
        }

        /// <summary>节的最后一个有效语句；尾部若是裸块则解包一层看其末句。</summary>
        private static Statement? LastEffectiveStatement(BlockStatement block)
        {
            if (block.Statements.Count == 0) return null;
            var last = block.Statements[block.Statements.Count - 1];
            if (last is BlockStatement nested && nested.Statements.Count > 0)
                return nested.Statements[nested.Statements.Count - 1];
            return last;
        }

        /// <summary>使节的终点不可达的显式控制流语句（C# 的 fallthrough 规则子集）。</summary>
        private static bool IsExplicitTerminator(Statement stmt) =>
            stmt is BreakStatement or ReturnStatement or ThrowStatement or ContinueStatement;

        public override object? VisitBlockStmt(UcmdParser.BlockStmtContext context)
            => VisitBlock(context.block());

        public override object? VisitBlock(UcmdParser.BlockContext context)
        {
            var block = new BlockStatement();
            SetPos(block, Start(context));
            foreach (var stmtCtx in context.statement())
            {
                var stmt = (Statement?)Visit(stmtCtx);
                if (stmt != null) block.Statements.Add(stmt);
            }
            return block;
        }

        public override object? VisitBreakStmt(UcmdParser.BreakStmtContext context)
        {
            var stmt = new BreakStatement();
            SetPos(stmt, Start(context));
            return stmt;
        }

        public override object? VisitContinueStmt(UcmdParser.ContinueStmtContext context)
        {
            var stmt = new ContinueStatement();
            SetPos(stmt, Start(context));
            return stmt;
        }

        public override object? VisitReturnStmt(UcmdParser.ReturnStmtContext context)
        {
            var stmt = new ReturnStatement();
            if (context.returnStatement() is UcmdParser.ReturnWithValueContext withValue)
            {
                stmt.Value = (Expression?)Visit(withValue.expression());
                SetPos(stmt, Start(withValue));
            }
            else
            {
                SetPos(stmt, Start(context.returnStatement()));
            }
            return stmt;
        }

        // try-catch-finally 真语义（2026-10；此前 catch 子句与 throw 被丢弃的降级已退役）：
        // catch 子句（类型名 + 可选变量 + 块）与 throw 语句（可选表达式）完整进 AST，
        // 执行器负责捕捉匹配与抛出语义（见 ExecutorBase.ExecuteTryStatement）。
        public override object? VisitTryStmt(UcmdParser.TryStmtContext context)
        {
            var ctx = context.tryStatement();
            var stmt = new TryStatement
            {
                TryBlock = (BlockStatement)VisitBlock(ctx.block())!
            };
            foreach (var catchCtx in ctx.catchClause())
            {
                var clause = new CatchClause
                {
                    Block = (BlockStatement)VisitBlock(catchCtx.block())!
                };
                if (catchCtx.parameterTypeName() != null)
                {
                    // 数组后缀（2026-11 jagged 批次）：catch (System.Exception[] ex)——
                    // [] 挂在 catchClause 层，GetText(parameterTypeName) 不含，手工拼回
                    int cb = catchCtx.LBRACKET().Length;
                    clause.TypeName = catchCtx.parameterTypeName().GetText() + BracketPairs(cb);
                    clause.VarName = catchCtx.IDENTIFIER() != null ? catchCtx.IDENTIFIER().GetText() : null;
                }
                SetPos(clause, Start(catchCtx));
                stmt.CatchClauses.Add(clause);
            }
            if (ctx.finallyClause() != null)
            {
                stmt.FinallyBlock = (BlockStatement)VisitBlock(ctx.finallyClause().block())!;
            }
            SetPos(stmt, Start(context));
            return stmt;
        }

        // throw：裸 'throw;'（重抛当前异常）与 'throw expr;'（要求 Exception 实例）都构建节点
        public override object? VisitThrowStmt(UcmdParser.ThrowStmtContext context)
        {
            var stmt = new ThrowStatement();
            var expr = context.throwStatement().expression();
            if (expr != null)
            {
                stmt.Value = (Expression)Visit(expr)!;
            }
            SetPos(stmt, Start(context));
            return stmt;
        }

        /// <summary>
        /// 编译期备注,由 AntlrDriver 拷入 Program.CompilerNotes
        /// </summary>
        public List<string> CompilerNotes { get; } = new List<string>();

        public override object? VisitCompoundAssignStmt(UcmdParser.CompoundAssignStmtContext context)
        {
            var ctx = context.compoundAssignmentStatement();
            return BuildExpressionOrAssignment(ctx.expression(0), ctx.compoundAssignOp(), ctx.expression(1));
        }

        public override object? VisitExprStmt(UcmdParser.ExprStmtContext context)
        {
            var expr = (Expression)Visit(context.expressionStatement().expression())!;
            var stmt = new ExpressionStatement { Expression = expr };
            stmt.Line = expr.Line;
            stmt.Column = expr.Column;
            return stmt;
        }

        /// <summary>Legacy ParseExpressionOrAssignment: compound assigns desugar to target = target op value.</summary>
        private Statement BuildExpressionOrAssignment(
            UcmdParser.ExpressionContext exprCtx,
            UcmdParser.CompoundAssignOpContext? opCtx,
            UcmdParser.ExpressionContext? valueCtx)
        {
            var expr = (Expression)Visit(exprCtx)!;
            if (opCtx != null && valueCtx != null)
            {
                var right = (Expression)Visit(valueCtx)!;
                var binOp = opCtx.Start.Type switch
                {
                    UcmdParser.PLUS_EQUAL => TokenType.Plus,
                    UcmdParser.MINUS_EQUAL => TokenType.Minus,
                    UcmdParser.STAR_EQUAL => TokenType.Asterisk,
                    UcmdParser.SLASH_EQUAL => TokenType.Slash,
                    UcmdParser.PERCENT_EQUAL => TokenType.Percent,
                    UcmdParser.QUESTION_QUESTION_EQUAL => TokenType.QuestionQuestion,
                    _ => throw new InvalidOperationException("unexpected compound op")
                };
                var binary = new BinaryExpression
                {
                    Left = expr,
                    Operator = binOp,
                    Right = right
                };
                binary.Line = expr.Line;
                binary.Column = expr.Column;
                var assign = new Assignment { Target = expr, Value = binary };
                assign.Line = expr.Line;
                assign.Column = expr.Column;
                return assign;
            }

            var stmt = new ExpressionStatement { Expression = expr };
            stmt.Line = expr.Line;
            stmt.Column = expr.Column;
            return stmt;
        }


        // NOTE (phase 2 relaxation): the legacy "Expression cannot span multiple lines"
        // validation was intentionally dropped — expressions (ternary, method chains,
        // initializers, argument lists) may span lines in the ANTLR parser.
        // ============================ expressions ============================

        public override object? VisitAssignmentExpression(UcmdParser.AssignmentExpressionContext context)
        {
            var target = (Expression)Visit(context.conditionalExpression())!;
            if (context.EQUAL() != null)
            {
                // RHS 槽是 expression（2026-10 lambda 批次）：f = x => x + 1 经此可达
                var value = (Expression)Visit(context.expression())!;
                var assign = new AssignmentExpression { Target = target, Value = value };
                assign.Line = target.Line;
                assign.Column = target.Column;
                return assign;
            }
            return target;
        }

        // ============================ lambda（2026-10 表达式体最小版） ============================
        // AST 形态：LambdaExpression { Parameters（名字表，无类型——动态绑定）, Body }。
        // 位置 = 首 token（参数名或 '('），与函数声明的定位习惯一致。

        public override object? VisitSimpleLambda(UcmdParser.SimpleLambdaContext context)
        {
            var lambda = new LambdaExpression
            {
                Body = (Expression)Visit(context.expression())!
            };
            lambda.Parameters.Add(context.IDENTIFIER().GetText());
            SetPos(lambda, Start(context));
            return lambda;
        }

        public override object? VisitParenLambda(UcmdParser.ParenLambdaContext context)
        {
            var lambda = new LambdaExpression
            {
                Body = (Expression)Visit(context.expression())!
            };
            var paramList = context.lambdaParamList();
            if (paramList != null)
            {
                foreach (var id in paramList.IDENTIFIER())
                    lambda.Parameters.Add(id.GetText());
            }
            SetPos(lambda, Start(context));
            return lambda;
        }

        // 语句体 lambda（2026-10 T2）：Body 为 null、BodyBlock 携带语句块；体内 return
        // 在 InvokeBody 经 ReturnException 取值（CallUserFunction 同骨架）
        public override object? VisitSimpleBlockLambda(UcmdParser.SimpleBlockLambdaContext context)
        {
            var lambda = new LambdaExpression
            {
                BodyBlock = (BlockStatement)VisitBlock(context.block())!
            };
            lambda.Parameters.Add(context.IDENTIFIER().GetText());
            SetPos(lambda, Start(context));
            return lambda;
        }

        public override object? VisitParenBlockLambda(UcmdParser.ParenBlockLambdaContext context)
        {
            var lambda = new LambdaExpression
            {
                BodyBlock = (BlockStatement)VisitBlock(context.block())!
            };
            var paramList = context.lambdaParamList();
            if (paramList != null)
            {
                foreach (var id in paramList.IDENTIFIER())
                    lambda.Parameters.Add(id.GetText());
            }
            SetPos(lambda, Start(context));
            return lambda;
        }

        public override object? VisitConditionalExpression(UcmdParser.ConditionalExpressionContext context)
        {
            var condition = (Expression)Visit(context.nullCoalescingExpression())!;
            if (context.QUESTION() != null)
            {
                var trueExpr = (Expression)Visit(context.expression())!;
                var falseCtx = context.conditionalExpression();
                var falseExpr = (Expression)Visit(falseCtx)!;
                var cond = new ConditionalExpression
                {
                    Condition = condition,
                    TrueExpression = trueExpr,
                    FalseExpression = falseExpr
                };
                SetPos(cond, Stop(falseCtx));
                return cond;
            }
            return condition;
        }

        /// <summary>Builds a left-associative binary chain: operand (op operand)*.</summary>
        private object BuildBinaryChain(ParserRuleContext ctx)
        {
            var left = (Expression)Visit(ctx.GetChild(0))!;
            for (int i = 1; i + 1 < ctx.ChildCount; i += 2)
            {
                var opTok = ((ITerminalNode)ctx.GetChild(i)).Symbol;
                var rightCtx = (ParserRuleContext)ctx.GetChild(i + 1);
                var right = (Expression)Visit(rightCtx)!;
                var binary = new BinaryExpression
                {
                    Left = left,
                    Operator = MapBinaryOp(opTok.Type),
                    Right = right
                };
                SetPos(binary, Stop(rightCtx));
                left = binary;
            }
            return left;
        }

        private static TokenType MapBinaryOp(int tokenType) => tokenType switch
        {
            UcmdParser.PLUS => TokenType.Plus,
            UcmdParser.MINUS => TokenType.Minus,
            UcmdParser.ASTERISK => TokenType.Asterisk,
            UcmdParser.SLASH => TokenType.Slash,
            UcmdParser.PERCENT => TokenType.Percent,
            UcmdParser.EQUAL_EQUAL => TokenType.EqualEqual,
            UcmdParser.BANG_EQUAL => TokenType.BangEqual,
            UcmdParser.LESS => TokenType.Less,
            UcmdParser.LESS_EQUAL => TokenType.LessEqual,
            UcmdParser.GREATER => TokenType.Greater,
            UcmdParser.GREATER_EQUAL => TokenType.GreaterEqual,
            UcmdParser.AMP_AMP => TokenType.AmpersandAmpersand,
            UcmdParser.PIPE_PIPE => TokenType.PipePipe,
            UcmdParser.AMP => TokenType.Ampersand,
            UcmdParser.PIPE => TokenType.Pipe,
            UcmdParser.CARET => TokenType.Caret,
            UcmdParser.QUESTION_QUESTION => TokenType.QuestionQuestion,
            _ => throw new InvalidOperationException($"unexpected binary operator token {tokenType}")
        };

        public override object? VisitNullCoalescingExpression(UcmdParser.NullCoalescingExpressionContext context)
            => BuildBinaryChain(context);

        public override object? VisitOrExpression(UcmdParser.OrExpressionContext context)
            => BuildBinaryChain(context);

        public override object? VisitAndExpression(UcmdParser.AndExpressionContext context)
            => BuildBinaryChain(context);

        // 位运算三层（2026-09）：| ^ & 与既有二元链同构，仅优先级层不同
        public override object? VisitBitwiseOrExpression(UcmdParser.BitwiseOrExpressionContext context)
            => BuildBinaryChain(context);

        public override object? VisitBitwiseXorExpression(UcmdParser.BitwiseXorExpressionContext context)
            => BuildBinaryChain(context);

        public override object? VisitBitwiseAndExpression(UcmdParser.BitwiseAndExpressionContext context)
            => BuildBinaryChain(context);

        public override object? VisitEqualityExpression(UcmdParser.EqualityExpressionContext context)
            => BuildBinaryChain(context);

        public override object? VisitComparisonExpression(UcmdParser.ComparisonExpressionContext context)
            => BuildBinaryChain(context);

        // 移位（2026-10）：shiftOp 是双 token 子规则（LESS LESS / GREATER GREATER），
        // 不能走 BuildBinaryChain（其按单 token 步进）；GetText() 把两 token 拼成 "<<" / ">>"
        public override object? VisitShiftExpression(UcmdParser.ShiftExpressionContext context)
        {
            var operands = context.additiveExpression();
            var left = (Expression)Visit(operands[0])!;
            var ops = context.shiftOp();
            for (int i = 0; i < ops.Length; i++)
            {
                var binary = new BinaryExpression
                {
                    Left = left,
                    Operator = ops[i].GetText() == "<<" ? TokenType.ShiftLeft : TokenType.ShiftRight,
                    Right = (Expression)Visit(operands[i + 1])!
                };
                SetPos(binary, Stop(ops[i]));
                left = binary;
            }
            return left;
        }

        public override object? VisitAdditiveExpression(UcmdParser.AdditiveExpressionContext context)
            => BuildBinaryChain(context);

        public override object? VisitMultiplicativeExpression(UcmdParser.MultiplicativeExpressionContext context)
            => BuildBinaryChain(context);

        public override object? VisitAsExpression(UcmdParser.AsExpressionContext context)
        {
            var expr = (Expression)Visit(context.equalityExpression())!;
            var typeNames = context.asTypeName();
            for (int i = 0; i < typeNames.Length; i++)
            {
                var asExpr = new AsExpression
                {
                    Expression = expr,
                    TypeName = BuildAsTypeName(typeNames[i])
                };
                SetPos(asExpr, Stop(typeNames[i]));
                expr = asExpr;
            }
            return expr;
        }

        /// <summary>
        /// 'as' / 'is' 类型名的统一构建（语法规则 asTypeName 与 isTypeName 逐字相同，两个构建器曾各写
        /// 一份逐字相同的实现——任何类型名构建的修改都必须双写）。入参是两个规则共有的原料，
        /// 不依赖具体的 Context 类型。数组后缀（T[]，2026-08 类型保真）：手工拼接分支追加；
        /// GetText() 分支已含 []（token 连接）。
        /// </summary>
        private string BuildRelaxedTypeName(
            UcmdParser.BuiltinTypeContext? builtinType,
            UcmdParser.GenericParamArgsContext? genericArgs,
            ITerminalNode[] identifiers,
            int bracketPairs,
            string rawText)
        {
            var suffix = BracketPairs(bracketPairs);
            if (builtinType != null) return builtinType.GetText() + suffix;
            if (genericArgs != null)
            {
                // Dotted base name + legacy-formatted generic args ("<A, B>").
                var idents = identifiers;
                var text = idents[0].GetText();
                for (int i = 1; i < idents.Length; i++) text += "." + idents[i].GetText();
                return text + BuildGenericParamArgs(genericArgs) + suffix;
            }
            return rawText; // 已含 []（规则 token 连接），追加会得 "char[][]" // IDENTIFIER (DOT IDENTIFIER)* -- no whitespace in tokens
        }

        private string BuildAsTypeName(UcmdParser.AsTypeNameContext ctx) =>
            BuildRelaxedTypeName(ctx.builtinType(), ctx.genericParamArgs(), ctx.IDENTIFIER(), ctx.LBRACKET().Length, ctx.GetText());

        public override object? VisitUnaryOpExpr(UcmdParser.UnaryOpExprContext context)
        {
            var opTok = context.Start;
            var operandCtx = context.unaryExpression();
            var operand = (Expression)Visit(operandCtx)!;
            var unary = new UnaryExpression
            {
                Operator = opTok.Type == UcmdParser.BANG ? TokenType.Bang
                    : opTok.Type == UcmdParser.MINUS ? TokenType.Minus
                    : TokenType.Tilde,
                Operand = operand
            };
            SetPos(unary, Stop(operandCtx));
            return unary;
        }

        public override object? VisitPrefixIncExpr(UcmdParser.PrefixIncExprContext context)
        {
            var opTok = context.Start;
            var operandCtx = context.unaryExpression();
            var operand = (Expression)Visit(operandCtx)!;
            var inc = new IncrementExpression
            {
                Operator = opTok.Type == UcmdParser.PLUS_PLUS ? TokenType.PlusPlus : TokenType.MinusMinus,
                Operand = operand,
                IsPrefix = true
            };
            SetPos(inc, Stop(operandCtx));
            return inc;
        }

        public override object? VisitCastExprAlt(UcmdParser.CastExprAltContext context)
            => VisitCastExpression(context.castExpression());

        public override object? VisitCastExpression(UcmdParser.CastExpressionContext context)
        {
            var cast = new CastExpression
            {
                TypeName = BuildCastTypeName(context.castTypeName()),
                Expression = (Expression)Visit(context.unaryExpression())!
            };
            SetPos(cast, Start(context)); // the '(' token
            return cast;
        }

        private string BuildCastTypeName(UcmdParser.CastTypeNameContext ctx)
        {
            string text;
            if (ctx.builtinType() != null)
            {
                text = ctx.builtinType().GetText();
            }
            else
            {
                var idents = ctx.IDENTIFIER();
                text = idents[0].GetText();
                for (int i = 1; i < idents.Length; i++) text += "." + idents[i].GetText();
            }
            var generics = ctx.castGenericArgs();
            if (generics != null)
            {
                var parts = new List<string>();
                foreach (var arg in generics.castTypeName()) parts.Add(BuildCastTypeName(arg));
                text += "<" + string.Join(", ", parts) + ">";
            }
            return text;
        }

        public override object? VisitPostfixExprAlt(UcmdParser.PostfixExprAltContext context)
            => VisitPostfixExpression(context.postfixExpression());

        public override object? VisitPostfixExpression(UcmdParser.PostfixExpressionContext context)
        {
            var expr = (Expression)Visit(context.primaryExpression())!;
            foreach (var opCtx in context.postfixOp())
            {
                expr = ApplyPostfixOp(expr, opCtx);
            }
            return expr;
        }

        private Expression ApplyPostfixOp(Expression expr, UcmdParser.PostfixOpContext opCtx)
        {
            switch (opCtx)
            {
                case UcmdParser.ConditionalCallOpContext call:
                {
                    var method = NewMethodCall(expr, call.IDENTIFIER().GetText(),
                        TypeArgText(call.genericParamArgs()), call.argumentList(), conditional: true);
                    return method;
                }
                case UcmdParser.ConditionalMemberOpContext member:
                {
                    var node = new MemberAccessExpression
                    {
                        Target = expr,
                        MemberName = member.IDENTIFIER().GetText(),
                        IsConditional = true
                    };
                    CopyPos(node, expr);
                    return node;
                }
                case UcmdParser.MemberCallOpContext call:
                {
                    return NewMethodCall(expr, call.IDENTIFIER().GetText(),
                        TypeArgText(call.genericParamArgs()), call.argumentList(), conditional: false);
                }
                case UcmdParser.MemberAccessOpContext member:
                {
                    var node = new MemberAccessExpression
                    {
                        Target = expr,
                        MemberName = member.IDENTIFIER().GetText()
                    };
                    CopyPos(node, expr);
                    return node;
                }
                case UcmdParser.SwitchExprOpContext switchExpr:
                {
                    // switch 表达式（2026-10 T2）：链目标即 scrutinee；臂三形态映射同语句形态
                    var node = new SwitchExpression { Scrutinee = expr };
                    foreach (var armCtx in switchExpr.switchArms().switchArm())
                    {
                        var arm = new SwitchExpressionArm();
                        if (armCtx.switchArmPattern() is UcmdParser.ArmTypePatternContext typePat)
                        {
                            arm.PatternTypeName = BuildIsTypeName(typePat.isTypeName());
                            arm.PatternBindingName = typePat.IDENTIFIER().GetText();
                        }
                        else if (armCtx.switchArmPattern() is UcmdParser.ArmDiscardContext)
                        {
                            arm.IsDiscard = true;
                        }
                        else if (armCtx.switchArmPattern() is UcmdParser.ArmConstantContext constPat)
                        {
                            arm.ConstantPattern = (Expression)Visit(constPat.expression())!;
                        }
                        if (armCtx.whenClause() != null)
                            arm.WhenCondition = (Expression)Visit(armCtx.whenClause().expression())!;
                        arm.Value = (Expression)Visit(armCtx.expression())!;
                        SetPos(arm, Start(armCtx));
                        node.Arms.Add(arm);
                    }
                    SetPos(node, Start(switchExpr));
                    return node;
                }
                case UcmdParser.IndexerOpContext indexer:
                {
                    var node = new IndexerExpression
                    {
                        Target = expr,
                        Index = (Expression)Visit(indexer.expression())!
                    };
                    CopyPos(node, expr);
                    return node;
                }
                case UcmdParser.ConditionalIndexerOpContext condIndexer:
                {
                    // ?[ null 条件索引器（2026-10）：x?[i]——target 为 null 时短路返回 null（索引不求值）
                    var node = new IndexerExpression
                    {
                        Target = expr,
                        Index = (Expression)Visit(condIndexer.expression())!,
                        IsConditional = true
                    };
                    CopyPos(node, expr);
                    return node;
                }
                case UcmdParser.GenericCallOpContext call:
                {
                    var node = new MethodCallExpression
                    {
                        Target = null!,
                        MethodName = (expr as IdentifierExpression)?.Name ?? string.Empty,
                        TypeArgument = TypeArgText(call.genericParamArgs())
                    };
                    CopyPos(node, expr);
                    AddArguments(node, call.argumentList());
                    return node;
                }
                case UcmdParser.GenericTypeRefOpContext typeRef:
                {
                    var typeArg = TypeArgText(typeRef.genericParamArgs());
                    if (expr is IdentifierExpression ident) ident.TypeArgument = typeArg;
                    else if (expr is MemberAccessExpression member) member.TypeArgument = typeArg;
                    return expr;
                }
                case UcmdParser.DirectCallOpContext call:
                {
                    // 标识符目标：名字进 MethodName、Target 置空（f(21) 的裸调用形态）。
                    // 非标识符目标（cap[0](3)、(f)(21)、expr(...)）：Target 必须保留——
                    // 此前无条件置空且 MethodName 落空串，目标被整个丢弃，调用沦为
                    // "Cannot find global method ''"。执行器按空方法名 + 委托目标直呼
                    var node = new MethodCallExpression
                    {
                        Target = expr is IdentifierExpression ? null! : expr,
                        MethodName = (expr as IdentifierExpression)?.Name ?? string.Empty
                    };
                    CopyPos(node, expr);
                    AddArguments(node, call.argumentList());
                    return node;
                }
                case UcmdParser.PostfixIncOpContext inc:
                {
                    var node = new IncrementExpression
                    {
                        Operand = expr,
                        Operator = TokenType.PlusPlus,
                        IsPrefix = false
                    };
                    SetPos(node, Pos(inc.PLUS_PLUS().Symbol));
                    return node;
                }
                case UcmdParser.PostfixDecOpContext dec:
                {
                    var node = new IncrementExpression
                    {
                        Operand = expr,
                        Operator = TokenType.MinusMinus,
                        IsPrefix = false
                    };
                    SetPos(node, Pos(dec.MINUS_MINUS().Symbol));
                    return node;
                }
                default:
                    throw new InvalidOperationException("unexpected postfix op " + opCtx.GetType().Name);
            }
        }

        private MethodCallExpression NewMethodCall(
            Expression target, string methodName, string? typeArg,
            UcmdParser.ArgumentListContext args, bool conditional)
        {
            var node = new MethodCallExpression
            {
                Target = target,
                MethodName = methodName,
                TypeArgument = typeArg,
                IsConditional = conditional
            };
            CopyPos(node, target);
            AddArguments(node, args);
            return node;
        }

        private static void CopyPos(AstNode node, AstNode from)
        {
            node.Line = from.Line;
            node.Column = from.Column;
        }

        private void AddArguments(MethodCallExpression node, UcmdParser.ArgumentListContext args)
        {
            foreach (var argCtx in args.expression())
            {
                node.Arguments.Add((Expression)Visit(argCtx)!);
            }
        }

        private string TypeArgText(UcmdParser.GenericParamArgsContext? ctx)
        {
            if (ctx == null) return null!;
            // Inner text only (no angle brackets), legacy format: args joined with ", ".
            var parts = new List<string>();
            foreach (var arg in ctx.genericParamArg()) parts.Add(BuildGenericParamArg(arg));
            return string.Join(", ", parts);
        }

        // ============================ primary ============================

        public override object? VisitNumberLiteral(UcmdParser.NumberLiteralContext context)
        {
            var tok = context.NUMBER().Symbol;
            var text = tok.Text;
            LiteralExpression literal;
            try
            {
                // C# 字面量语义（2026-09 float-literal 批次）：f/F -> float，
                // d/D 或无后缀小数/指数 -> double，无后缀整数 -> int。
                // 此前无后缀小数被折算为 float，导致字面量以 object 传递时
                // （序列化/params object[]/反射匹配）出现 Single/Double 精确类型差异。
                var hasFloatSuffix = text.EndsWith("f", StringComparison.OrdinalIgnoreCase);
                var body = text.TrimEnd('f', 'F', 'd', 'D');
                var isDecimal = body.Contains('.') || body.Contains('e') || body.Contains('E');
                if (hasFloatSuffix)
                {
                    literal = new LiteralExpression
                    {
                        Type = LiteralType.Float,
                        Value = float.Parse(body, CultureInfo.InvariantCulture)
                    };
                }
                else if (isDecimal)
                {
                    literal = new LiteralExpression
                    {
                        Type = LiteralType.Double,
                        Value = double.Parse(body, CultureInfo.InvariantCulture)
                    };
                }
                else
                {
                    literal = new LiteralExpression
                    {
                        Type = LiteralType.Integer,
                        Value = int.Parse(body)
                    };
                }
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException)
            {
                // Legacy wraps this via ParseWithErrors' generic catch, reporting at
                // the token AFTER the number with the raw exception message.
                var after = tok.TokenIndex + 1 < _tokens.Size ? _tokens.Get(tok.TokenIndex + 1) : tok;
                var (line, col) = Pos(after);
                AddError(line, col, ex.Message, legacyPrefix: false);
                literal = new LiteralExpression { Type = LiteralType.Integer, Value = 0 };
            }
            SetPos(literal, Pos(tok));
            return literal;
        }


        public override object? VisitHexLiteral(UcmdParser.HexLiteralContext context)
        {
            var tok = context.HEX_INTEGER().Symbol;
            var digits = tok.Text.Substring(2); // strip 0x/0X
            LiteralExpression literal;
            try
            {
                // 十六进制整数字面量（2026-09 hex 批次）：int -> long -> ulong 逐级尝试。
                // uint 跳过（C# 里 0xFFFFFFFF 是 uint）：UCMD 算术体系只认 int/long/ulong/float/double，
                // 产出一个 uint 字面量会让 +/== 掉进运算符重载兜底。
                // 注意：int.TryParse 的 HexNumber 允许符号位回绕（0xdeadBEEF 会得到负数），
                // 先按 ulong 解析再逐级收窄，保证掩码形态的字面量保持正值。
                if (!ulong.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var u))
                    throw new OverflowException($"Hex literal '{tok.Text}' does not fit in ulong");

                object value = u <= (ulong)int.MaxValue ? (object)(int)u
                    : u <= (ulong)long.MaxValue ? (object)(long)u
                    : u;

                literal = new LiteralExpression { Type = LiteralType.Integer, Value = value };
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException)
            {
                var after = tok.TokenIndex + 1 < _tokens.Size ? _tokens.Get(tok.TokenIndex + 1) : tok;
                var (line, col) = Pos(after);
                AddError(line, col, ex.Message, legacyPrefix: false);
                literal = new LiteralExpression { Type = LiteralType.Integer, Value = 0 };
            }
            SetPos(literal, Pos(tok));
            return literal;
        }

        public override object? VisitStringLiteral(UcmdParser.StringLiteralContext context)
        {
            var tok = context.STRING().Symbol;
            var literal = new LiteralExpression
            {
                Type = LiteralType.String,
                Value = UnescapeStringToken(tok.Text)
            };
            SetPos(literal, Pos(tok));
            return literal;
        }

        // 逐字字符串（2026-11-19 DEF-8）：@"..."——无转义处理（"" → "），保留原始换行。
        // Windows 路径是 agent 高频形态：@"C:\Assets\M.mat" 免去双反斜杠（shell 剪碎后
        // 的高发错误源）。token 文本含 @ 与首尾引号，这里剥壳并折叠成对引号。
        public override object? VisitVerbatimStringLiteral(UcmdParser.VerbatimStringLiteralContext context)
        {
            var tok = context.VERBATIM_STRING().Symbol;
            var text = tok.Text;
            // 容错：未闭合形态（规则允许 EOF 截断？本规则要求闭合引号——防御性剥壳）
            var body = text.Length >= 2 ? text.Substring(2, text.Length - 3) : "";
            var literal = new LiteralExpression
            {
                Type = LiteralType.String,
                Value = body.Replace("\"\"", "\"")
            };
            SetPos(literal, Pos(tok));
            return literal;
        }

        // RELAXED: char 字面量（legacy 词法器将 ' 视为 Unknown token，直接拒绝）。
        public override object? VisitCharLiteral(UcmdParser.CharLiteralContext context)
        {
            var tok = context.CHAR().Symbol;
            var literal = new LiteralExpression
            {
                Type = LiteralType.Char,
                Value = ParseCharLiteral(tok.Text)
            };
            SetPos(literal, Pos(tok));
            return literal;
        }

        /// <summary>
        /// 解析 'x' / '\n' / '\u00B0' 形式的 char 字面量（token 文本含两侧引号）。
        /// 转义解码走共享的 TryDecodeEscape（与 UnescapeStringToken / UnescapeInterpText
        /// 三处一致）。词法层备选只有「1 个普通字符」「'\' + 任意单字符」「\u + 恰好 4 位
        /// 十六进制」——代理区码位照 C# 语义产出孤立代理项；\UXXXXXXXX 不在 char 字面量
        /// 词法备选里（代理对塞不进单个 char，C# 同样拒绝），\xN 在 char 里也进不了词法
        /// （'\\' . 吃掉 \x 后闭合引号对不上，仍是词法错误，与 \U-in-char 同类）。
        /// </summary>
        private static char ParseCharLiteral(string tokenText)
        {
            var body = tokenText.Substring(1, tokenText.Length - 2);
            if (body.Length == 1) return body[0];
            if (body.Length >= 2 && body[0] == '\\')
            {
                if (TryDecodeEscape(body, 0, out var decoded, out int consumed)
                    && consumed == body.Length && decoded.Length == 1)
                {
                    return decoded[0];
                }
                // 宽松回落（既有行为不变）：无效/未知转义吞反斜杠留字母（'\u' → 'u'）
                return body[1];
            }
            return body[0];
        }

        /// <summary>
        /// 普通字符串 token 文本解码：C# 简单转义（\a \b \f \n \r \t \v \\ \" \0 \'）、
        /// \uXXXX / \UXXXXXXXX、\x 变长转义全部经共享的 TryDecodeEscape 解码（三个解码点
        /// 一致）；未知/无效转义维持宽松——吞反斜杠、余下原样（"C:\Users\Public" 直接可用，
        /// 刻意的 LLM 友好设计，C# 反而报 CS1009）。
        /// </summary>
        private static string UnescapeStringToken(string tokenText)
        {
            // Strip the leading quote and the trailing quote (if present).
            var body = tokenText;
            if (body.StartsWith('"')) body = body.Substring(1);
            if (body.EndsWith('"')) body = body.Substring(0, body.Length - 1);

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < body.Length; i++)
            {
                char c = body[i];
                if (c == '\\' && i + 1 < body.Length)
                {
                    if (TryDecodeEscape(body, i, out var decoded, out int consumed))
                    {
                        sb.Append(decoded);
                        i += consumed - 1;
                        continue;
                    }
                    // 宽松回落（既有行为不变）：吞反斜杠留字母（"\q" → "q"）
                    sb.Append(body[++i]);
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// 统一转义解码助手（普通字符串 / 插值文本 / char 字面量三个解码点共用）。
        /// 支持 C# 简单转义 \a \b \f \n \r \t \v \\ \" \0 \'、\uXXXX（4 位十六进制 →
        /// 单个 char；代理区码位照 C# 语义产出孤立代理项）、\UXXXXXXXX（8 位 → Unicode
        /// 标量值，BMP 外经 char.ConvertFromUtf32 产出代理对）、\x 变长转义（后跟 1-4 位
        /// 十六进制、贪婪取最多 4 位 → 单个 char，C# 语义：直接 (char)cp，无代理对逻辑）。
        /// 位数不足 / 非十六进制（\x 后没有十六进制位同样不算有效转义）/ \U 超出标量范围
        /// （&gt;0x10FFFF 或落在 D800-DFFF 代理区）时返回 false —— 调用方回落到各自的宽松
        /// 行为（吞反斜杠），与未知转义一致，不引入新的报错路径。
        /// </summary>
        private static bool TryDecodeEscape(string s, int escIndex, out string value, out int consumed)
        {
            value = "";
            consumed = 0;
            if (escIndex + 1 >= s.Length) return false;

            char kind = s[escIndex + 1];
            switch (kind)
            {
                case 'a': value = "\a"; consumed = 2; return true;
                case 'b': value = "\b"; consumed = 2; return true;
                case 'f': value = "\f"; consumed = 2; return true;
                case 'v': value = "\v"; consumed = 2; return true;
                case '0': value = "\0"; consumed = 2; return true;
                case '\'': value = "'"; consumed = 2; return true;
                case 'n': value = "\n"; consumed = 2; return true;
                case 't': value = "\t"; consumed = 2; return true;
                case 'r': value = "\r"; consumed = 2; return true;
                case '\\': value = "\\"; consumed = 2; return true;
                case '"': value = "\""; consumed = 2; return true;
                case 'x':
                {
                    // C# \x：1-4 位十六进制、贪婪取最多 4 位，产出单个 UTF-16 码元
                    // （无代理对逻辑——4 位封顶必然塞得进单个 char）
                    int cp = 0, digits = 0;
                    while (digits < 4 && escIndex + 2 + digits < s.Length
                           && Uri.IsHexDigit(s[escIndex + 2 + digits]))
                    {
                        cp = cp * 16 + Uri.FromHex(s[escIndex + 2 + digits]);
                        digits++;
                    }
                    if (digits == 0) return false;
                    value = ((char)cp).ToString();
                    consumed = 2 + digits;
                    return true;
                }
                case 'u':
                case 'U':
                {
                    int digits = kind == 'u' ? 4 : 8;
                    if (escIndex + 2 + digits > s.Length) return false;

                    int cp = 0;
                    for (int k = 0; k < digits; k++)
                    {
                        char h = s[escIndex + 2 + k];
                        if (!Uri.IsHexDigit(h)) return false;
                        cp = cp * 16 + Uri.FromHex(h);
                    }

                    if (kind == 'u')
                    {
                        value = ((char)cp).ToString();
                    }
                    else
                    {
                        if (cp > 0x10FFFF || (cp >= 0xD800 && cp <= 0xDFFF)) return false;
                        value = char.ConvertFromUtf32(cp);
                    }
                    consumed = 2 + digits;
                    return true;
                }
                default:
                    return false;
            }
        }

        public override object? VisitBooleanLiteral(UcmdParser.BooleanLiteralContext context)
        {
            var literal = new LiteralExpression
            {
                Type = LiteralType.Boolean,
                Value = context.BOOLEAN().GetText() == "true"
            };
            SetPos(literal, Start(context));
            return literal;
        }

        public override object? VisitNullLiteral(UcmdParser.NullLiteralContext context)
        {
            var literal = new LiteralExpression { Type = LiteralType.Null, Value = null };
            SetPos(literal, Start(context));
            return literal;
        }

        public override object? VisitNewExprAlt(UcmdParser.NewExprAltContext context)
            => Visit(context.newExpression());

        public override object? VisitParenExpr(UcmdParser.ParenExprContext context)
        {
            var inner = (Expression)Visit(context.expression())!;
            var paren = new ParenthesizedExpression { Expression = inner };
            paren.Line = inner.Line;
            paren.Column = inner.Column;
            return paren;
        }

        public override object? VisitTypeKeywordIdentifier(UcmdParser.TypeKeywordIdentifierContext context)
        {
            var ident = new IdentifierExpression { Name = context.GetText() };
            SetPos(ident, Start(context));
            return ident;
        }

        public override object? VisitIdentifierExpr(UcmdParser.IdentifierExprContext context)
        {
            var ident = new IdentifierExpression { Name = context.IDENTIFIER().GetText() };
            SetPos(ident, Start(context));
            return ident;
        }

        public override object? VisitDefaultExprAlt(UcmdParser.DefaultExprAltContext context)
        {
            var d = new DefaultExpression
            {
                TypeName = context.defaultExpression().typeNameForDefault().GetText()
            };
            SetPos(d, Start(context));
            return d;
        }

        public override object? VisitTypeofExprAlt(UcmdParser.TypeofExprAltContext context)
        {
            // typeof（2026-10 语法规则化）：实参走类型位（parameterTypeName + 可选数组后缀），
            // GetText() 原样进 AST，求值期用 usings 解析——点分/泛型/嵌套一步到位
            var n = new TypeofExpression
            {
                TypeName = context.typeofExpression().typeofTypeName().GetText()
            };
            SetPos(n, Start(context));
            return n;
        }

        public override object? VisitNameofExprAlt(UcmdParser.NameofExprAltContext context)
        {
            // nameof 取点分名的最后一段（C# 语义：nameof(a.b.c) == "c"）
            var dotted = context.nameofExpression().dottedIdentifier();
            var idents = dotted.IDENTIFIER();
            var name = idents[idents.Length - 1].GetText();
            var n = new NameofExpression { Name = name };
            SetPos(n, Start(context));
            return n;
        }

        public override object? VisitIsExpression(UcmdParser.IsExpressionContext context)
        {
            var expr = (Expression)Visit(context.asExpression())!;
            var typeNames = context.isTypeName();
            var declarators = context.IDENTIFIER();
            for (int i = 0; i < typeNames.Length; i++)
            {
                var isExpr = new IsExpression
                {
                    Expression = expr,
                    TypeName = BuildIsTypeName(typeNames[i]),
                    // 声明模式（2026-10）：x is T y 的悬垂声明符——与本规则直属的
                    // IDENTIFIER token 一一对应（isTypeName 的标识符是嵌套上下文的子节点）
                    BindingName = i < declarators.Length ? declarators[i].GetText() : null
                };
                SetPos(isExpr, Stop(typeNames[i]));
                expr = isExpr;
            }
            return expr;
        }

        private string BuildIsTypeName(UcmdParser.IsTypeNameContext ctx) =>
            BuildRelaxedTypeName(ctx.builtinType(), ctx.genericParamArgs(), ctx.IDENTIFIER(), ctx.LBRACKET().Length, ctx.GetText());

        // ============================ new expressions ============================

        public override object? VisitImplicitlyTypedArray(UcmdParser.ImplicitlyTypedArrayContext context)
        {
            var array = new ArrayLiteralExpression();
            SetPos(array, Start(context)); // the 'new' token
            var list = context.expressionList();
            if (list != null)
            {
                foreach (var elem in list.expression()) array.Elements.Add((Expression)Visit(elem)!);
            }
            return array;
        }

        public override object? VisitAnonymousObject(UcmdParser.AnonymousObjectContext context)
        {
            var obj = new ObjectLiteralExpression();
            SetPos(obj, Start(context)); // the 'new' token
            var list = context.objectPropertyList();
            if (list != null)
            {
                foreach (var prop in list.objectProperty())
                {
                    string key = prop.IDENTIFIER() != null
                        ? prop.IDENTIFIER().GetText()
                        : UnescapeStringToken(prop.STRING().GetText());
                    obj.Properties.Add((key, (Expression)Visit(prop.expression())!));
                }
            }
            return obj;
        }

        public override object? VisitNewArray(UcmdParser.NewArrayContext context)
        {
            var sizeCtx = context.expression();
            var initList = context.expressionList();
            bool hasInitializerBraces = context.LBRACE() != null;

            // 尾部 [][] 层数（2026-11 jagged 批次）：LBRACKET 列表的第一对是尺寸/空位对，
            // 其后每多一对 [] 即多一层——拼进 ElementTypeName（解析层 [][] 后缀循环原样吃掉）。
            int extraLevels = context.LBRACKET().Length - 1;
            var jaggedSuffix = BracketPairs(extraLevels);

            if (sizeCtx == null && !hasInitializerBraces)
            {
                // Legacy: "Array creation must have either a size expression or an initializer"
                var lastRb = context.RBRACKET()[context.RBRACKET().Length - 1].Symbol;
                var after = _tokens.Get(lastRb.TokenIndex + 1);
                var (line, col) = Pos(after);
                AddError(line, col, "Array creation must have either a size expression or an initializer");
            }

            if (extraLevels > 0 && hasInitializerBraces)
            {
                // jagged 嵌套初始化器（new int[][] { {1}, {2} }）刻意不支持：平铺初始化器
                // 表达不了嵌套行；C# 的 new int[3][] { ... } 同样非法。报错指路尺寸式。
                var (errLine, errCol) = Start(context);
                AddError(errLine, errCol,
                    "Array initializers are not supported on jagged array creation — use the sized form 'new T[n][]' and assign each row ('g[i] = new T[m]'), or use List<List<T>>",
                    legacyPrefix: false);
            }

            if (sizeCtx == null)
            {
                // 类型保真（2026-08，曾是 legacy 的元素类型丢弃点）：new T[]{...} 映射为
                // NewArrayExpression（ElementTypeName=T，无 size 时元素数即大小）——求值产出
                // 强类型 T[] 而非 object[]。Split(new char[]{','}) 等需要具体类型数组的 API
                // 依赖这一点。无初始化器时同样映射（空 T[]，语义与 C# 的 new T[]{} 一致）。
                var typedArray = new NewArrayExpression
                {
                    ElementTypeName = BuildNewTypeName(context.newTypeName()) + jaggedSuffix,
                    SizeExpression = null
                };
                SetPos(typedArray, Start(context));
                if (initList != null)
                {
                    foreach (var elem in initList.expression()) typedArray.Initializers.Add((Expression)Visit(elem)!);
                }
                return typedArray;
            }

            var newArray = new NewArrayExpression
            {
                ElementTypeName = BuildNewTypeName(context.newTypeName()) + jaggedSuffix,
                SizeExpression = (Expression)Visit(sizeCtx)!
            };
            SetPos(newArray, Start(context));
            if (initList != null)
            {
                foreach (var elem in initList.expression()) newArray.Initializers.Add((Expression)Visit(elem)!);
            }
            return newArray;
        }

        public override object? VisitNewObject(UcmdParser.NewObjectContext context)
        {
            var node = new NewObjectExpression
            {
                TypeName = BuildNewTypeName(context.newTypeName())
            };
            SetPos(node, Start(context)); // the 'new' token
            var args = context.argumentList();
            if (args != null)
            {
                foreach (var arg in args.expression()) node.Arguments.Add((Expression)Visit(arg)!);
            }

            // 集合/对象初始化器（2026-09 collection-initializer 批次）：
            // { e1, e2 }            -> Initializer（逐个 Add）
            // { {k, v}, {k, v} }    -> Initializer（元素是二元 ArrayLiteral，Add(k, v)）
            // { Prop = v }          -> ObjectProperties（属性赋值）
            // C# 不允许两种元素混用；此处静态报错。
            var init = context.newInitializer();
            if (init != null)
            {
                foreach (var elem in init.initializerElement())
                {
                    if (elem is UcmdParser.PairInitializerContext pair)
                    {
                        var pairList = (Expression)Visit(pair)!;
                        (node.Initializer ??= new List<Expression>()).Add(pairList);
                    }
                    else if (elem is UcmdParser.PropertyInitializerContext prop)
                    {
                        var propCtx = prop.objectProperty();
                        var value = (Expression)Visit(propCtx.expression())!;
                        var nameTok = propCtx.IDENTIFIER() != null
                            ? propCtx.IDENTIFIER().Symbol
                            : propCtx.STRING().Symbol;
                        var name = nameTok.Text.Trim('"');
                        (node.ObjectProperties ??= new List<(string, Expression)>()).Add((name, value));
                        if (propCtx.COLON() != null)
                        {
                            var (line, col) = Pos(nameTok);
                            AddError(line, col,
                                "':' is not allowed in a typed object initializer; use 'Prop = value' (anonymous objects accept both)",
                                legacyPrefix: false);
                        }
                    }
                    else
                    {
                        var exprCtx = ((UcmdParser.ExpressionInitializerContext)elem).expression();
                        (node.Initializer ??= new List<Expression>()).Add((Expression)Visit(exprCtx)!);
                    }
                }

                if (node.Initializer != null && node.ObjectProperties != null)
                {
                    var (line, col) = Start(context);
                    AddError(line, col,
                        "Cannot mix collection initializer elements and object initializer properties in the same '{ }'",
                        legacyPrefix: false);
                }
            }
            return node;
        }

        public override object? VisitPairInitializer(UcmdParser.PairInitializerContext context)
        {
            // 字典二元组 { k, v }：映射为二元 ArrayLiteral，执行器按 Add(k, v) 处理
            var node = new ArrayLiteralExpression();
            SetPos(node, Start(context));
            foreach (var e in context.expressionList().expression())
                node.Elements.Add((Expression)Visit(e)!);
            return node;
        }

        private string BuildNewTypeName(UcmdParser.NewTypeNameContext ctx)
        {
            string text;
            if (ctx.builtinType() != null)
            {
                text = ctx.builtinType().GetText();
            }
            else
            {
                var idents = ctx.IDENTIFIER();
                text = idents[0].GetText();
                for (int i = 1; i < idents.Length; i++) text += "." + idents[i].GetText();
            }
            var generics = ctx.genericParamArgs();
            if (generics != null)
            {
                text += BuildGenericParamArgs(generics);
            }
            return text;
        }

        // ============================ interpolated strings ============================

        public override object? VisitInterpolatedStringLiteral(UcmdParser.InterpolatedStringLiteralContext context)
            => VisitInterpolatedString(context.interpolatedString());

        public override object? VisitInterpolatedString(UcmdParser.InterpolatedStringContext context)
        {
            var startTok = context.INTERP_START().Symbol;
            var (startLine, startCol) = Pos(startTok);

            var result = new InterpolatedStringExpression { Line = startLine, Column = startCol };

            string? pending = null;
            foreach (var part in context.interpPart())
            {
                var textNode = part.INTERP_TEXT();
                var escNode = part.INTERP_ESC_LBRACE();
                var braceNode = part.LBRACE();

                if (textNode != null)
                {
                    pending = (pending ?? "") + UnescapeInterpText(textNode.GetText());
                }
                else if (escNode != null)
                {
                    // Legacy flushes the pending text at EVERY '{', even the first
                    // half of a '{{' escape, then appends a literal '{'.
                    result.Segments.Add(pending ?? "");
                    pending = "{";
                }
                else if (braceNode != null)
                {
                    result.Segments.Add(pending ?? "");
                    pending = null;

                    var exprCtx = part.expression();
                    if (exprCtx != null)
                    {
                        PushHoleRemap(braceNode.Symbol, startLine);
                        Expression holeExpr;
                        try
                        {
                            holeExpr = (Expression)Visit(exprCtx)!;
                        }
                        finally
                        {
                            _remaps.Pop();
                        }

                        // RELAXED: C# 对齐与格式说明符（{x,5} / {x:F2} / {x,-5:0.00}）。
                        // 不脱糖到 AST 新节点，而是包一层 string.Format("{0,...}", expr)，
                        // 保持 InterpolatedStringExpression.Segments 结构不变（Executor/
                        // SafetyChecker 零改动），legacy 解析器对这类输入直接拒绝（relaxed）。
                        if (part.interpAlignment() != null || part.interpFormat() != null)
                        {
                            holeExpr = WrapHoleWithStringFormat(
                                holeExpr, part.interpAlignment(), part.interpFormat(),
                                startLine, startCol);
                        }
                        result.Segments.Add(holeExpr);
                    }
                    else
                    {
                        // Empty hole. Legacy drops all-whitespace holes silently,
                        // but a hole whose trimmed content is non-empty (e.g. only
                        // a comment) makes the sub-parse fail at the '}' marker.
                        var raw = HoleRawText(braceNode.Symbol, part.RBRACE().Symbol);
                        if (raw.Trim().Length > 0)
                        {
                            AddError(startLine, startCol, "Unexpected token: RightBrace");
                        }
                    }
                }
            }

            // INTERP_END flushes the final text segment (possibly empty).
            result.Segments.Add(pending ?? "");

            if (result.Segments.Count == 1 && result.Segments[0] is string onlyText)
            {
                return new LiteralExpression
                {
                    Line = startLine,
                    Column = startCol,
                    Type = LiteralType.String,
                    Value = onlyText
                };
            }
            return result;
        }

        /// <summary>
        /// 把带对齐/格式说明符的插值洞脱糖为 string.Format("{0[,align][:fmt]}", expr)。
        /// alignment/format 的 GetText() 含前导分隔符（",-5" / ":F2"），直接拼接。
        /// </summary>
        private static Expression WrapHoleWithStringFormat(
            Expression holeExpr,
            UcmdParser.InterpAlignmentContext? alignment,
            UcmdParser.InterpFormatContext? format,
            int line, int col)
        {
            var formatString = "{0"
                + (alignment?.GetText() ?? "")
                + (format?.GetText() ?? "")
                + "}";

            var call = new MethodCallExpression
            {
                Line = line,
                Column = col,
                Target = new IdentifierExpression { Line = line, Column = col, Name = "string" },
                MethodName = "Format",
            };
            call.Arguments.Add(new LiteralExpression
            {
                Line = line,
                Column = col,
                Type = LiteralType.String,
                Value = formatString
            });
            call.Arguments.Add(holeExpr);
            return call;
        }

        /// <summary>
        /// 插值字符串文本转义：与普通字符串完全对齐（2026-10；此前仅 \" 与 \u/\U，
        /// \n/\t 等连反斜杠原样保留为两字符——历史行为定位为与旧手写解析器兼容，
        /// 但 LLM 写日志插值 $"line1\nline2" 频率极高，字面反斜杠输出属高频踩坑，闭合）。
        /// 另解码 }} → 单个 }（C# 语义；{{ 是词法层独立 token，不落进本函数）。孤立 }
        /// 保持字面量（宽松扩展：C# 报错，UCMD 接受——只增不偏）。本函数按单个
        /// INTERP_TEXT token 调用，洞后紧跟的 }}（如插值 {x} 后接 }}）经 ANTLR 最大
        /// munch 落在同一 token 内，此处处理即覆盖。
        /// </summary>
        private static string UnescapeInterpText(string text)
        {
            if (!text.Contains('\\') && !text.Contains("}}")) return text;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '}' && i + 1 < text.Length && text[i + 1] == '}')
                {
                    sb.Append('}');
                    i++;
                    continue;
                }
                if (text[i] == '\\' && i + 1 < text.Length)
                {
                    if (TryDecodeEscape(text, i, out var decoded, out int consumed))
                    {
                        sb.Append(decoded);
                        i += consumed - 1;
                        continue;
                    }
                    // 与 UnescapeStringToken 同一宽松回落：未知/无效转义吞反斜杠留字母
                    sb.Append(text[++i]);
                }
                else
                {
                    sb.Append(text[i]);
                }
            }
            return sb.ToString();
        }

        private string HoleRawText(IToken openBrace, IToken closeBrace)
        {
            int from = openBrace.StopIndex + 1;
            int to = closeBrace.StartIndex - 1;
            if (to < from) return "";
            return _source.Substring(from, to - from + 1);
        }

        /// <summary>
        /// Reproduces the legacy sub-lexer coordinate system for hole contents:
        /// the hole source is trimmed, then tokenized from line 1 / column 1.
        /// </summary>
        private void PushHoleRemap(IToken openBrace, int interpStartLine)
        {
            int index = openBrace.StopIndex + 1;
            while (index < _source.Length && char.IsWhiteSpace(_source[index])) index++;
            var (l0, c0) = LineColOfIndex(Math.Min(index, _source.Length));
            _remaps.Push(new InterpRemap(interpStartLine, l0, c0));
        }
    }
}
