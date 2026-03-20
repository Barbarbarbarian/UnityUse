using System;
using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 语法分析器
    /// </summary>
    public class Parser
    {
        private readonly List<Token> _tokens;
        private int _current;
        private ParseResult _parseResult;

        public Parser(List<Token> tokens)
        {
            _tokens = tokens ?? new List<Token>();
            _current = 0;
            _parseResult = null;
        }

        /// <summary>
        /// 解析 Token 列表为 AST（兼容旧接口，遇到第一个错误就抛出）
        /// </summary>
        public Program Parse()
        {
            var program = new Program();

            while (!IsAtEnd())
            {
                try
                {
                    var stmt = ParseStatement();
                    if (stmt != null)
                    {
                        program.Statements.Add(stmt);
                    }
                }
                catch (ScriptParseException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new ScriptParseException(Peek().Line, Peek().Column, ex.Message);
                }
            }

            return program;
        }

        /// <summary>
        /// 解析 Token 列表为 AST，收集所有错误而非遇到第一个就停止
        /// </summary>
        public ParseResult ParseWithErrors()
        {
            _parseResult = new ParseResult();
            var program = new Program();

            while (!IsAtEnd())
            {
                try
                {
                    var stmt = ParseStatement();
                    if (stmt != null)
                    {
                        program.Statements.Add(stmt);
                    }
                }
                catch (ScriptParseException ex)
                {
                    // 记录错误
                    _parseResult.AddError(ex.Line, ex.Column, ex.Message);

                    // 跳到下一个语句边界，继续解析
                    Synchronize();
                }
                catch (Exception ex)
                {
                    // 其他异常也记录
                    _parseResult.AddError(Peek().Line, Peek().Column, ex.Message);
                    Synchronize();
                }
            }

            _parseResult.Program = program;
            return _parseResult;
        }

        /// <summary>
        /// 错误恢复：跳到下一个语句边界继续解析
        /// </summary>
        private void Synchronize()
        {
            // 跳过当前 token
            Advance();

            while (!IsAtEnd())
            {
                // 分号表示语句结束
                if (Previous().Type == TokenType.Semicolon)
                {
                    return;
                }

                // 右花括号表示块结束
                if (Peek().Type == TokenType.RightBrace)
                {
                    return;
                }

                // 检查是否是下一个语句的开始关键字
                switch (Peek().Type)
                {
                    case TokenType.Var:
                    case TokenType.Int:
                    case TokenType.Float:
                    case TokenType.StringKeyword:
                    case TokenType.Bool:
                    case TokenType.If:
                    case TokenType.For:
                    case TokenType.Foreach:
                    case TokenType.While:
                        return;
                }

                Advance();
            }
        }

        #region Statement Parsing

        private Statement ParseStatement()
        {
            // 检查是否是类型关键字的静态方法调用（如 string.Format, int.Parse）
            if (IsTypeKeywordStaticAccess())
            {
                return ParseExpressionOrAssignmentStatement();
            }

            if (Match(TokenType.Var)) return ParseVarDeclaration();
            if (Match(TokenType.Int)) return ParseVarDeclaration();  // int i = 0
            if (Match(TokenType.Float)) return ParseVarDeclaration(); // float f = 0.5f
            if (Match(TokenType.StringKeyword)) return ParseVarDeclaration(); // string s = ""
            if (Match(TokenType.Bool)) return ParseVarDeclaration(); // bool b = true

            // using 语句
            if (Match(TokenType.Using)) return ParseUsingStatement();

            // 显式类型声明 (如 Button saveBtn = null;)
            if (IsExplicitTypeDeclaration())
            {
                return ParseExplicitTypeDeclaration();
            }

            if (Match(TokenType.If)) return ParseIfStatement();
            if (Match(TokenType.For)) return ParseForStatement();
            if (Match(TokenType.Foreach)) return ParseForEachStatement();
            if (Match(TokenType.While)) return ParseWhileStatement();
            if (Match(TokenType.Break)) return ParseBreakStatement();
            if (Match(TokenType.Continue)) return ParseContinueStatement();
            if (Match(TokenType.Return)) return ParseReturnStatement();
            if (Check(TokenType.LeftBrace))
            {
                // 区分对象字面量和代码块
                if (IsObjectLiteralStart())
                {
                    return ParseExpressionOrAssignmentStatement();
                }
                else
                {
                    Advance(); // consume LeftBrace
                    return ParseBlock();
                }
            }

            return ParseExpressionOrAssignmentStatement();
        }

        /// <summary>
        /// 检查是否是类型关键字的静态成员访问（如 string.Format, int.Parse）
        /// </summary>
        private bool IsTypeKeywordStaticAccess()
        {
            var current = Peek();
            var next = PeekNext();

            // 如果当前是类型关键字，且下一个是 . 则是静态方法调用
            if ((current.Type == TokenType.Int ||
                 current.Type == TokenType.Float ||
                 current.Type == TokenType.StringKeyword ||
                 current.Type == TokenType.Bool) &&
                next.Type == TokenType.Dot)
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// 检测是否是显式类型声明，如 Button saveBtn = null;
        /// 模式: Identifier Identifier [Equal | Semicolon | 语句边界]
        /// </summary>
        private bool IsExplicitTypeDeclaration()
        {
            if (!Check(TokenType.Identifier)) return false;

            var next = PeekNext();
            if (next.Type != TokenType.Identifier) return false;

            if (_current + 2 >= _tokens.Count) return false;
            var afterVarName = _tokens[_current + 2];

            // 明确的变量声明
            if (afterVarName.Type == TokenType.Equal ||
                afterVarName.Type == TokenType.Semicolon)
            {
                return true;
            }

            // 检查是否是语句边界（可以省略分号）
            // EOF 或 RightBrace
            if (afterVarName.Type == TokenType.EOF ||
                afterVarName.Type == TokenType.RightBrace)
            {
                return true;
            }

            // 换行后的语句关键字
            var varNameToken = _tokens[_current + 1];
            if (afterVarName.Line != varNameToken.Line)
            {
                // 跨行后是语句开始关键字
                switch (afterVarName.Type)
                {
                    case TokenType.Var:
                    case TokenType.Int:
                    case TokenType.Float:
                    case TokenType.StringKeyword:
                    case TokenType.Bool:
                    case TokenType.If:
                    case TokenType.For:
                    case TokenType.Foreach:
                    case TokenType.While:
                    case TokenType.Break:
                    case TokenType.Continue:
                    case TokenType.Return:
                    case TokenType.Identifier: // 也可能是另一个显式类型声明
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 解析显式类型声明，如 Button saveBtn = null;
        /// </summary>
        private VarDeclaration ParseExplicitTypeDeclaration()
        {
            var line = Peek().Line;
            var column = Peek().Column;

            // 消费类型名
            var typeName = Advance().Value;

            // 消费变量名
            var name = Advance().Value;

            Expression initializer = null;
            // 默认使用变量名结束位置
            var lastToken = Previous();
            int exprEndLine = lastToken.Line;
            int exprEndColumn = lastToken.Column + lastToken.Value.Length;

            if (Match(TokenType.Equal))
            {
                var equalLine = Previous().Line;

                // 检查是否是允许跨行的表达式
                var allowMultiline = Check(TokenType.LeftBrace) || Check(TokenType.LeftBracket) ||
                                     IsNewArrayInitialization();

                initializer = ParseExpression();
                // 保存表达式结束位置
                lastToken = Previous();
                exprEndLine = lastToken.Line;
                exprEndColumn = lastToken.Column + lastToken.Value.Length;

                // 检查是否跨行表达式（对象和数组字面量除外）
                if (!allowMultiline && exprEndLine != equalLine)
                {
                    var equalToken = _tokens[_current - 2]; // '=' token
                    throw new ScriptParseException(equalToken.Line, equalToken.Column + 1,
                        "Expression cannot span multiple lines");
                }
            }

            // 检查分号，如果缺失且不在语句边界则报错
            ConsumeSemicolonOrError(exprEndLine, exprEndColumn);

            return new VarDeclaration
            {
                Line = line,
                Column = column,
                TypeName = typeName,
                Name = name,
                Initializer = initializer
            };
        }

        private VarDeclaration ParseVarDeclaration()
        {
            var line = Previous().Line;
            var column = Previous().Column;

            // 获取类型关键字（如果不是 var 则存储类型名）
            var typeToken = Previous();
            string? typeName = null;
            if (typeToken.Type != TokenType.Var)
            {
                typeName = typeToken.Value;
            }

            // 变量名
            if (!Check(TokenType.Identifier))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected variable name after type");
            }
            var name = Advance().Value;

            Expression initializer = null;
            // 默认使用变量名结束位置
            var lastToken = Previous();
            int exprEndLine = lastToken.Line;
            int exprEndColumn = lastToken.Column + lastToken.Value.Length;

            if (Match(TokenType.Equal))
            {
                var equalLine = Previous().Line;

                // 检查是否是允许跨行的表达式
                // 1. 对象字面量 { ... }
                // 2. 数组字面量 [ ... ]
                // 3. C# 风格数组初始化 new Type[] { ... }
                var allowMultiline = Check(TokenType.LeftBrace) || Check(TokenType.LeftBracket) ||
                                     IsNewArrayInitialization();

                initializer = ParseExpression();
                // 保存表达式结束位置
                lastToken = Previous();
                exprEndLine = lastToken.Line;
                exprEndColumn = lastToken.Column + lastToken.Value.Length;

                // 检查是否跨行表达式（对象和数组字面量除外）
                if (!allowMultiline && exprEndLine != equalLine)
                {
                    var equalToken = _tokens[_current - 2]; // '=' token
                    throw new ScriptParseException(equalToken.Line, equalToken.Column + 1,
                        "Expression cannot span multiple lines");
                }
            }

            // 检查分号，如果缺失且不在语句边界则报错
            ConsumeSemicolonOrError(exprEndLine, exprEndColumn);

            return new VarDeclaration
            {
                Line = line,
                Column = column,
                TypeName = typeName,
                Name = name,
                Initializer = initializer
            };
        }

        /// <summary>
        /// 检查当前位置是否是 C# 风格数组/对象初始化，允许跨行：
        /// - new Type[] { ... }
        /// - new[] { ... }
        /// - new { ... }
        /// </summary>
        private bool IsNewArrayInitialization()
        {
            if (!Check(TokenType.New)) return false;

            var remaining = _tokens.Count - _current;
            if (remaining < 3) return false;

            var idx = _current + 1; // 跳过 new
            if (idx >= _tokens.Count) return false;

            var token = _tokens[idx];

            // 情况 1: new[] { ... } - 隐式类型数组
            if (token.Type == TokenType.LeftBracket)
            {
                idx++;
                if (idx >= _tokens.Count) return false;
                if (_tokens[idx].Type != TokenType.RightBracket) return false;
                idx++;
                if (idx >= _tokens.Count) return false;
                return _tokens[idx].Type == TokenType.LeftBrace;
            }

            // 情况 2: new { ... } - 匿名对象
            if (token.Type == TokenType.LeftBrace)
            {
                return true;
            }

            // 情况 3: new Type[] { ... } - 显式类型数组
            // 需要至少 5 个 token: new, Type, [, ], {
            if (remaining < 5) return false;

            // 检查类型名（标识符或类型关键字）
            if (token.Type != TokenType.Identifier &&
                token.Type != TokenType.Int &&
                token.Type != TokenType.Float &&
                token.Type != TokenType.StringKeyword &&
                token.Type != TokenType.Bool)
                return false;

            idx++;
            if (idx >= _tokens.Count) return false;

            // 检查 [
            if (_tokens[idx].Type != TokenType.LeftBracket) return false;
            idx++;

            // 检查 ]
            if (_tokens[idx].Type != TokenType.RightBracket) return false;
            idx++;

            // 检查 {
            return _tokens[idx].Type == TokenType.LeftBrace;
        }

        /// <summary>
        /// 解析表达式或赋值（不消费分号），用于 for 循环的初始化和迭代部分
        /// </summary>
        private Statement ParseExpressionOrAssignment()
        {
            var expr = ParseExpression();

            // 检查是否是简单赋值 (=)
            if (Match(TokenType.Equal))
            {
                var value = ParseExpression();
                return new Assignment
                {
                    Line = expr.Line,
                    Column = expr.Column,
                    Target = expr,
                    Value = value
                };
            }

            // 检查是否是复合赋值 (+=, -=, *=, /=, %=)
            TokenType compoundOp = TokenType.Unknown;
            if (Match(TokenType.PlusEqual)) compoundOp = TokenType.Plus;
            else if (Match(TokenType.MinusEqual)) compoundOp = TokenType.Minus;
            else if (Match(TokenType.StarEqual)) compoundOp = TokenType.Asterisk;
            else if (Match(TokenType.SlashEqual)) compoundOp = TokenType.Slash;
            else if (Match(TokenType.PercentEqual)) compoundOp = TokenType.Percent;

            if (compoundOp != TokenType.Unknown)
            {
                var rightValue = ParseExpression();

                // 转换为: target = target op value
                var binaryExpr = new BinaryExpression
                {
                    Line = expr.Line,
                    Column = expr.Column,
                    Left = expr,
                    Operator = compoundOp,
                    Right = rightValue
                };

                return new Assignment
                {
                    Line = expr.Line,
                    Column = expr.Column,
                    Target = expr,
                    Value = binaryExpr
                };
            }

            return new ExpressionStatement
            {
                Line = expr.Line,
                Column = expr.Column,
                Expression = expr
            };
        }

        /// <summary>
        /// 解析表达式或赋值语句（消费分号），用于独立语句
        /// </summary>
        private Statement ParseExpressionOrAssignmentStatement()
        {
            var result = ParseExpressionOrAssignment();
            // 获取表达式结束位置
            var prev = Previous();
            ConsumeSemicolonOrError(prev.Line, prev.Column + prev.Value.Length);
            return result;
        }

        /// <summary>
        /// 消费分号，如果缺失则报错。
        /// 报错时使用传入的表达式结束位置，而非当前 token 的位置。
        /// </summary>
        /// <param name="exprEndLine">表达式结束行号</param>
        /// <param name="exprEndColumn">表达式结束列号</param>
        private void ConsumeSemicolonOrError(int exprEndLine, int exprEndColumn)
        {
            if (!Match(TokenType.Semicolon))
            {
                throw new ScriptParseException(exprEndLine, exprEndColumn,
                    "Expected ';' after expression");
            }
        }

        private IfStatement ParseIfStatement()
        {
            var line = Previous().Line;
            var column = Previous().Column;

            if (!Match(TokenType.LeftParen))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '(' after 'if'");
            }

            var condition = ParseExpression();

            if (!Match(TokenType.RightParen))
            {
                var prev = Previous();
                throw new ScriptParseException(prev.Line, prev.Column + prev.Value.Length,
                    "Expected ')' after condition");
            }

            var thenBranch = ParseControlFlowBody();
            Statement elseBranch = null;

            if (Match(TokenType.Else))
            {
                elseBranch = ParseControlFlowBody();
            }

            return new IfStatement
            {
                Line = line,
                Column = column,
                Condition = condition,
                ThenBranch = thenBranch,
                ElseBranch = elseBranch
            };
        }

        private ForStatement ParseForStatement()
        {
            var line = Previous().Line;
            var column = Previous().Column;

            if (!Match(TokenType.LeftParen))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '(' after 'for'");
            }

            Statement initializer = null;
            if (Check(TokenType.Var) || Check(TokenType.Int) || Check(TokenType.Float))
            {
                Advance(); // 消费类型关键字
                initializer = ParseVarDeclaration();
            }
            else if (!Check(TokenType.Semicolon))
            {
                initializer = ParseExpressionOrAssignment();
            }
            else
            {
                Match(TokenType.Semicolon);
            }

            Expression condition = null;
            if (!Check(TokenType.Semicolon))
            {
                condition = ParseExpression();
            }
            Match(TokenType.Semicolon);

            Statement iterator = null;
            if (!Check(TokenType.RightParen))
            {
                iterator = ParseExpressionOrAssignment();
            }

            if (!Match(TokenType.RightParen))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected ')' after for clauses");
            }

            var body = ParseControlFlowBody();

            return new ForStatement
            {
                Line = line,
                Column = column,
                Initializer = initializer,
                Condition = condition,
                Iterator = iterator,
                Body = body
            };
        }

        private ForEachStatement ParseForEachStatement()
        {
            var line = Previous().Line;
            var column = Previous().Column;

            if (!Match(TokenType.LeftParen))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '(' after 'foreach'");
            }

            if (!Match(TokenType.Var))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected 'var' in foreach");
            }

            if (!Check(TokenType.Identifier))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected variable name in foreach");
            }
            var varName = Advance().Value;

            if (!Match(TokenType.In))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected 'in' in foreach");
            }

            var iterable = ParseExpression();

            if (!Match(TokenType.RightParen))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected ')' after foreach");
            }

            var body = ParseControlFlowBody();

            return new ForEachStatement
            {
                Line = line,
                Column = column,
                VariableName = varName,
                Iterable = iterable,
                Body = body
            };
        }

        private WhileStatement ParseWhileStatement()
        {
            var line = Previous().Line;
            var column = Previous().Column;

            if (!Match(TokenType.LeftParen))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '(' after 'while'");
            }

            var condition = ParseExpression();

            if (!Match(TokenType.RightParen))
            {
                var prev = Previous();
                throw new ScriptParseException(prev.Line, prev.Column + prev.Value.Length,
                    "Expected ')' after condition");
            }

            var body = ParseControlFlowBody();

            return new WhileStatement
            {
                Line = line,
                Column = column,
                Condition = condition,
                Body = body
            };
        }

        private BlockStatement ParseBlock()
        {
            var line = Previous().Line;
            var column = Previous().Column;
            var block = new BlockStatement { Line = line, Column = column };

            while (!IsAtEnd() && !Check(TokenType.RightBrace))
            {
                block.Statements.Add(ParseStatement());
            }

            if (!Match(TokenType.RightBrace))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '}' after block");
            }

            return block;
        }

        /// <summary>
        /// 解析控制流语句的 body（for/foreach/while/if 的分支）。
        /// 在这些上下文中，{ } 总是被解析为代码块，而不是对象字面量。
        /// </summary>
        private Statement ParseControlFlowBody()
        {
            if (Check(TokenType.LeftBrace))
            {
                Advance(); // consume LeftBrace
                return ParseBlock();
            }
            return ParseStatement();
        }

        /// <summary>
        /// 检查当前的 { 是否是对象字面量的开始
        /// 启发式规则：
        /// - 空对象 {} → 对象字面量
        /// - { "string": 或 { identifier: 模式 → 对象字面量
        /// - 否则 → 代码块
        /// </summary>
        private bool IsObjectLiteralStart()
        {
            // 查看第二个 token
            var nextIndex = _current + 1;
            if (nextIndex >= _tokens.Count) return false;

            var next = _tokens[nextIndex];

            // 空对象 {}
            if (next.Type == TokenType.RightBrace)
            {
                return true;
            }

            // 字符串键 { "key":
            if (next.Type == TokenType.StringLiteral)
            {
                var colonIndex = nextIndex + 1;
                if (colonIndex < _tokens.Count && _tokens[colonIndex].Type == TokenType.Colon)
                {
                    return true;
                }
            }

            // 标识符键 { key:
            if (next.Type == TokenType.Identifier)
            {
                var colonIndex = nextIndex + 1;
                if (colonIndex < _tokens.Count && _tokens[colonIndex].Type == TokenType.Colon)
                {
                    return true;
                }
            }

            return false;
        }

        private BreakStatement ParseBreakStatement()
        {
            var line = Previous().Line;
            var column = Previous().Column;
            Match(TokenType.Semicolon); // 可选的分号
            return new BreakStatement
            {
                Line = line,
                Column = column
            };
        }

        private ContinueStatement ParseContinueStatement()
        {
            var line = Previous().Line;
            var column = Previous().Column;
            Match(TokenType.Semicolon); // 可选的分号
            return new ContinueStatement
            {
                Line = line,
                Column = column
            };
        }

        private ReturnStatement ParseReturnStatement()
        {
            var line = Previous().Line;
            var column = Previous().Column;

            // 可选的返回值表达式
            Expression value = null;
            if (!Check(TokenType.Semicolon) && !IsAtStatementBoundaryForReturn())
            {
                value = ParseExpression();
            }

            // 消费可选的分号
            Match(TokenType.Semicolon);

            return new ReturnStatement
            {
                Line = line,
                Column = column,
                Value = value
            };
        }

        /// <summary>
        /// 解析 using 语句: using Namespace.SubNamespace;
        /// </summary>
        private UsingStatement ParseUsingStatement()
        {
            var line = Previous().Line;
            var column = Previous().Column;

            // 解析命名空间名（支持点分隔）
            if (!Check(TokenType.Identifier))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected namespace name after 'using'");
            }

            var namespaceName = Advance().Value;

            // 支持点分隔的命名空间: using A.B.C;
            while (Match(TokenType.Dot) && Check(TokenType.Identifier))
            {
                namespaceName += "." + Advance().Value;
            }

            // 消费可选的分号
            Match(TokenType.Semicolon);

            return new UsingStatement
            {
                Line = line,
                Column = column,
                Namespace = namespaceName
            };
        }

        /// <summary>
        /// 检查当前位置是否是 return 语句的边界（用于判断是否有返回值表达式）
        /// </summary>
        private bool IsAtStatementBoundaryForReturn()
        {
            if (IsAtEnd()) return true;
            var currentType = Peek().Type;
            // 右花括号表示块结束
            if (currentType == TokenType.RightBrace) return true;
            return false;
        }

        #endregion

        #region Expression Parsing

        private Expression ParseExpression()
        {
            return ParseConditionalExpression();
        }

        /// <summary>
        /// 解析三元条件表达式 (condition ? true : false)
        /// </summary>
        private Expression ParseConditionalExpression()
        {
            var condition = ParseOrExpression();

            if (Match(TokenType.Question))
            {
                var trueExpr = ParseExpression();  // 右结合，所以递归调用 ParseExpression
                Expect(TokenType.Colon, "Expected ':' in conditional expression");
                var falseExpr = ParseConditionalExpression();  // 右结合
                return new ConditionalExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Condition = condition,
                    TrueExpression = trueExpr,
                    FalseExpression = falseExpr
                };
            }

            return condition;
        }

        private Expression ParseOrExpression()
        {
            var left = ParseAndExpression();

            while (Match(TokenType.PipePipe))
            {
                var right = ParseAndExpression();
                left = new BinaryExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Left = left,
                    Operator = TokenType.PipePipe,
                    Right = right
                };
            }

            return left;
        }

        private Expression ParseAndExpression()
        {
            var left = ParseAsExpression();

            while (Match(TokenType.AmpersandAmpersand))
            {
                var right = ParseAsExpression();
                left = new BinaryExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Left = left,
                    Operator = TokenType.AmpersandAmpersand,
                    Right = right
                };
            }

            return left;
        }

        /// <summary>
        /// 解析 as 类型转换表达式 (expr as TypeName)
        /// </summary>
        private Expression ParseAsExpression()
        {
            var expr = ParseEqualityExpression();

            while (Match(TokenType.As))
            {
                if (!Check(TokenType.Identifier))
                {
                    throw new ScriptParseException(Peek().Line, Peek().Column,
                        "Expected type name after 'as'");
                }
                var typeName = Advance().Value;
                expr = new AsExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Expression = expr,
                    TypeName = typeName
                };
            }

            return expr;
        }

        private Expression ParseEqualityExpression()
        {
            var left = ParseComparisonExpression();

            while (Match(TokenType.EqualEqual) || Match(TokenType.BangEqual))
            {
                var op = Previous().Type;
                var right = ParseComparisonExpression();
                left = new BinaryExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Left = left,
                    Operator = op,
                    Right = right
                };
            }

            return left;
        }

        private Expression ParseComparisonExpression()
        {
            var left = ParseAdditiveExpression();

            while (Match(TokenType.Less) || Match(TokenType.LessEqual) ||
                   Match(TokenType.Greater) || Match(TokenType.GreaterEqual))
            {
                var op = Previous().Type;
                var right = ParseAdditiveExpression();
                left = new BinaryExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Left = left,
                    Operator = op,
                    Right = right
                };
            }

            return left;
        }

        private Expression ParseAdditiveExpression()
        {
            var left = ParseMultiplicativeExpression();

            while (Match(TokenType.Plus) || Match(TokenType.Minus))
            {
                var op = Previous().Type;
                var right = ParseMultiplicativeExpression();
                left = new BinaryExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Left = left,
                    Operator = op,
                    Right = right
                };
            }

            return left;
        }

        private Expression ParseMultiplicativeExpression()
        {
            var left = ParseUnaryExpression();

            while (Match(TokenType.Asterisk) || Match(TokenType.Slash) || Match(TokenType.Percent))
            {
                var op = Previous().Type;
                var right = ParseUnaryExpression();
                left = new BinaryExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Left = left,
                    Operator = op,
                    Right = right
                };
            }

            return left;
        }

        private Expression ParseUnaryExpression()
        {
            // 前缀自增/自减 ++i, --i
            if (Match(TokenType.PlusPlus) || Match(TokenType.MinusMinus))
            {
                var op = Previous().Type;
                var operand = ParseUnaryExpression();
                return new IncrementExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Operator = op,
                    Operand = operand,
                    IsPrefix = true
                };
            }

            // 其他一元运算符
            if (Match(TokenType.Bang) || Match(TokenType.Minus))
            {
                var op = Previous().Type;
                var operand = ParseUnaryExpression();
                return new UnaryExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Operator = op,
                    Operand = operand
                };
            }

            return ParsePostfixExpression();
        }

        private Expression ParsePostfixExpression()
        {
            var expr = ParsePrimaryExpression();

            while (true)
            {
                if (Match(TokenType.Dot))
                {
                    if (!Check(TokenType.Identifier))
                    {
                        var prev = Previous();
                        throw new ScriptParseException(prev.Line, prev.Column + prev.Value.Length,
                            "Expected member name after '.'");
                    }
                    var memberName = Advance().Value;

                    // 检查是否是泛型方法调用 <Type>
                    string typeArg = null;
                    if (Match(TokenType.Less))
                    {
                        typeArg = ParseDottedTypeName();

                        if (!Match(TokenType.Greater))
                        {
                            throw new ScriptParseException(Peek().Line, Peek().Column,
                                "Expected '>' after type argument");
                        }
                    }

                    // 检查是否是方法调用
                    if (Match(TokenType.LeftParen))
                    {
                        var args = new List<Expression>();
                        if (!Check(TokenType.RightParen))
                        {
                            do
                            {
                                args.Add(ParseExpression());
                            } while (Match(TokenType.Comma));
                        }

                        if (!Match(TokenType.RightParen))
                        {
                            throw new ScriptParseException(Peek().Line, Peek().Column,
                                "Expected ')' after arguments");
                        }

                        expr = new MethodCallExpression
                        {
                            Line = expr.Line,
                            Column = expr.Column,
                            Target = expr,
                            MethodName = memberName,
                            TypeArgument = typeArg
                        };
                        ((MethodCallExpression)expr).Arguments.AddRange(args);
                    }
                    else
                    {
                        expr = new MemberAccessExpression
                        {
                            Line = expr.Line,
                            Column = expr.Column,
                            Target = expr,
                            MemberName = memberName
                        };
                    }
                }
                else if (Match(TokenType.LeftBracket))
                {
                    var index = ParseExpression();
                    if (!Match(TokenType.RightBracket))
                    {
                        throw new ScriptParseException(Peek().Line, Peek().Column,
                            "Expected ']' after index");
                    }
                    expr = new IndexerExpression
                    {
                        Line = expr.Line,
                        Column = expr.Column,
                        Target = expr,
                        Index = index
                    };
                }
                else if (Check(TokenType.Less) && IsGenericMethodCall())
                {
                    // 泛型方法调用（直接在标识符后，如 GetComponent<Rigidbody>()）
                    // 需要用 lookahead 区分泛型调用和比较运算符
                    Advance(); // 消费 <

                    var typeArg = ParseDottedTypeName();

                    if (!Match(TokenType.Greater))
                    {
                        throw new ScriptParseException(Peek().Line, Peek().Column,
                            "Expected '>' after type argument");
                    }

                    if (!Match(TokenType.LeftParen))
                    {
                        throw new ScriptParseException(Peek().Line, Peek().Column,
                            "Expected '(' after type argument in generic method call");
                    }

                    var args = new List<Expression>();
                    if (!Check(TokenType.RightParen))
                    {
                        do
                        {
                            args.Add(ParseExpression());
                        } while (Match(TokenType.Comma));
                    }

                    if (!Match(TokenType.RightParen))
                    {
                        throw new ScriptParseException(Peek().Line, Peek().Column,
                            "Expected ')' after arguments");
                    }

                    var identExpr = expr as IdentifierExpression;
                    expr = new MethodCallExpression
                    {
                        Line = expr.Line,
                        Column = expr.Column,
                        Target = null,
                        MethodName = identExpr?.Name ?? string.Empty,
                        TypeArgument = typeArg
                    };
                    ((MethodCallExpression)expr).Arguments.AddRange(args);
                }
                else if (Match(TokenType.LeftParen))
                {
                    // 直接方法调用（无目标，全局方法）
                    var args = new List<Expression>();
                    if (!Check(TokenType.RightParen))
                    {
                        do
                        {
                            args.Add(ParseExpression());
                        } while (Match(TokenType.Comma));
                    }

                    if (!Match(TokenType.RightParen))
                    {
                        throw new ScriptParseException(Peek().Line, Peek().Column,
                            "Expected ')' after arguments");
                    }

                    var identExpr = expr as IdentifierExpression;
                    expr = new MethodCallExpression
                    {
                        Line = expr.Line,
                        Column = expr.Column,
                        Target = null,
                        MethodName = identExpr?.Name ?? string.Empty
                    };
                    ((MethodCallExpression)expr).Arguments.AddRange(args);
                }
                // 后缀自增/自减 i++, i--
                else if (Match(TokenType.PlusPlus) || Match(TokenType.MinusMinus))
                {
                    var op = Previous().Type;
                    expr = new IncrementExpression
                    {
                        Line = Previous().Line,
                        Column = Previous().Column,
                        Operator = op,
                        Operand = expr,
                        IsPrefix = false
                    };
                }
                else
                {
                    break;
                }
            }

            return expr;
        }

        private Expression ParsePrimaryExpression()
        {
            // 数字
            if (Match(TokenType.Number))
            {
                var value = Previous().Value;
                var line = Previous().Line;
                var column = Previous().Column;

                if (value.Contains('.') || value.Contains('e') || value.Contains('E') ||
                    value.EndsWith("f", StringComparison.OrdinalIgnoreCase))
                {
                    return new LiteralExpression
                    {
                        Line = line,
                        Column = column,
                        Type = LiteralType.Float,
                        Value = float.Parse(value.TrimEnd('f', 'F'),
                            System.Globalization.CultureInfo.InvariantCulture)
                    };
                }
                else
                {
                    return new LiteralExpression
                    {
                        Line = line,
                        Column = column,
                        Type = LiteralType.Integer,
                        Value = int.Parse(value)
                    };
                }
            }

            // 字符串
            if (Match(TokenType.StringLiteral))
            {
                return new LiteralExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Type = LiteralType.String,
                    Value = Previous().Value
                };
            }

            // 插值字符串
            if (Check(TokenType.InterpolatedString))
            {
                return ParseInterpolatedString();
            }

            // 布尔
            if (Match(TokenType.Boolean))
            {
                return new LiteralExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Type = LiteralType.Boolean,
                    Value = Previous().Value == "true"
                };
            }

            // null
            if (Match(TokenType.Null))
            {
                return new LiteralExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Type = LiteralType.Null,
                    Value = null
                };
            }

            // new 表达式
            if (Match(TokenType.New))
            {
                return ParseNewExpression();
            }

            // 括号表达式
            if (Match(TokenType.LeftParen))
            {
                var expr = ParseExpression();
                if (!Match(TokenType.RightParen))
                {
                    var prev = Previous();
                    throw new ScriptParseException(prev.Line, prev.Column + prev.Value.Length,
                        "Expected ')' after expression");
                }
                return new ParenthesizedExpression
                {
                    Line = expr.Line,
                    Column = expr.Column,
                    Expression = expr
                };
            }

            // 类型关键字作为静态成员访问（如 string.Format, int.Parse）
            if (Match(TokenType.Int) || Match(TokenType.Float) ||
                Match(TokenType.StringKeyword) || Match(TokenType.Bool))
            {
                var keyword = Previous();
                // 返回类型名作为标识符表达式，后续 ParsePostfixExpression 会处理 . 访问
                return new IdentifierExpression
                {
                    Line = keyword.Line,
                    Column = keyword.Column,
                    Name = keyword.Value  // "int", "float", "string", "bool"
                };
            }

            // 类型关键字作为标识符（用于静态方法调用，如 string.Format）
            if (Match(TokenType.Int) || Match(TokenType.Float) ||
                Match(TokenType.StringKeyword) || Match(TokenType.Bool))
            {
                return new IdentifierExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Name = Previous().Value
                };
            }

            // 标识符
            if (Match(TokenType.Identifier))
            {
                return new IdentifierExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Name = Previous().Value
                };
            }

            throw new ScriptParseException(Peek().Line, Peek().Column,
                $"Unexpected token: {Peek().Type}");
        }

        /// <summary>
        /// 解析插值字符串 $"text {expr} text"
        /// </summary>
        private Expression ParseInterpolatedString()
        {
            var line = Peek().Line;
            var column = Peek().Column;
            var result = new InterpolatedStringExpression { Line = line, Column = column };

            // 收集所有段
            while (Check(TokenType.InterpolatedString) || Check(TokenType.LeftBrace))
            {
                if (Match(TokenType.InterpolatedString))
                {
                    // 文本段
                    var text = Previous().Value;
                    result.Segments.Add(text);
                }
                else if (Match(TokenType.LeftBrace))
                {
                    // 表达式段 - 解析直到 RightBrace
                    var expr = ParseExpression();
                    result.Segments.Add(expr);

                    // 消费 }
                    if (!Match(TokenType.RightBrace))
                    {
                        if (_parseResult != null)
                        {
                            _parseResult.AddError(Peek().Line, Peek().Column, "Expected '}' in interpolated string");
                        }
                        // 尝试恢复：跳到下一个可能的 token
                        while (!IsAtEnd() && !Check(TokenType.RightBrace) &&
                               !Check(TokenType.InterpolatedString) &&
                               !Check(TokenType.Semicolon))
                        {
                            Advance();
                        }
                        Match(TokenType.RightBrace);
                    }
                }
                else
                {
                    break;
                }
            }

            // 如果只有一个文本段且没有表达式，简化为普通字符串
            if (result.Segments.Count == 1 && result.Segments[0] is string onlyText)
            {
                return new LiteralExpression
                {
                    Line = line,
                    Column = column,
                    Type = LiteralType.String,
                    Value = onlyText
                };
            }

            return result;
        }

        private Expression ParseNewExpression()
        {
            var line = Previous().Line;
            var column = Previous().Column;

            // 检查是否是隐式类型数组: new[] { ... }
            if (Match(TokenType.LeftBracket))
            {
                if (!Match(TokenType.RightBracket))
                {
                    throw new ScriptParseException(Peek().Line, Peek().Column,
                        "Expected ']' after 'new['");
                }
                return ParseImplicitlyTypedArrayInitializer(line, column);
            }

            // 检查是否是匿名对象: new { ... }
            if (Check(TokenType.LeftBrace))
            {
                return ParseAnonymousObject(line, column);
            }

            // 支持类型名或类型关键字 (int, float, string, bool)
            string typeName;
            if (Check(TokenType.Identifier))
            {
                typeName = Advance().Value;
                // 支持完全限定类型名: UnityEngine.Vector3
                while (Match(TokenType.Dot) && Check(TokenType.Identifier))
                {
                    typeName += "." + Advance().Value;
                }
            }
            else if (Check(TokenType.Int) || Check(TokenType.Float) ||
                     Check(TokenType.StringKeyword) || Check(TokenType.Bool))
            {
                typeName = Advance().Value;
            }
            else
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected type name after 'new'");
            }

            // 检查是否是泛型类型: new List<string>() 或 new Dictionary<string, int>()
            if (Match(TokenType.Less))
            {
                var typeArgs = new List<string> { ParseDottedTypeName() };
                while (Match(TokenType.Comma))
                {
                    typeArgs.Add(ParseDottedTypeName());
                }
                if (!Match(TokenType.Greater))
                {
                    throw new ScriptParseException(Peek().Line, Peek().Column,
                        "Expected '>' after type arguments in generic type");
                }
                typeName = typeName + "<" + string.Join(", ", typeArgs) + ">";
            }

            // 检查是否是数组初始化: new Type[] { ... }
            if (Check(TokenType.LeftBracket))
            {
                return ParseNewArrayExpression(typeName, line, column);
            }

            // 普通对象创建: new Type(args)
            var newExpr = new NewObjectExpression
            {
                Line = line,
                Column = column,
                TypeName = typeName
            };

            // 参数
            if (Match(TokenType.LeftParen))
            {
                if (!Check(TokenType.RightParen))
                {
                    do
                    {
                        newExpr.Arguments.Add(ParseExpression());
                    } while (Match(TokenType.Comma));
                }

                if (!Match(TokenType.RightParen))
                {
                    throw new ScriptParseException(Peek().Line, Peek().Column,
                        "Expected ')' after constructor arguments");
                }
            }

            return newExpr;
        }

        /// <summary>
        /// 解析隐式类型数组初始化: new[] { elem1, elem2, ... }
        /// </summary>
        private Expression ParseImplicitlyTypedArrayInitializer(int line, int column)
        {
            if (!Match(TokenType.LeftBrace))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '{' after 'new[]'");
            }

            var arrayExpr = new ArrayLiteralExpression { Line = line, Column = column };

            if (!Check(TokenType.RightBrace))
            {
                do
                {
                    arrayExpr.Elements.Add(ParseExpression());
                } while (Match(TokenType.Comma));
            }

            if (!Match(TokenType.RightBrace))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '}' after array elements");
            }

            return arrayExpr;
        }

        /// <summary>
        /// 解析匿名对象: new { key = value, key2 = value2 }
        /// </summary>
        private Expression ParseAnonymousObject(int line, int column)
        {
            Advance(); // 消费 {

            var objExpr = new ObjectLiteralExpression { Line = line, Column = column };

            if (!Check(TokenType.RightBrace))
            {
                do
                {
                    // key = value 语法（C# 风格）
                    string key;
                    if (Match(TokenType.StringLiteral))
                    {
                        key = Previous().Value;
                    }
                    else if (Match(TokenType.Identifier))
                    {
                        key = Previous().Value;
                    }
                    else
                    {
                        throw new ScriptParseException(Peek().Line, Peek().Column,
                            "Expected property name in anonymous object");
                    }

                    if (!Match(TokenType.Equal))
                    {
                        throw new ScriptParseException(Peek().Line, Peek().Column,
                            "Expected '=' after property name in anonymous object");
                    }

                    var value = ParseExpression();
                    objExpr.Properties.Add((key, value));
                } while (Match(TokenType.Comma));
            }

            if (!Match(TokenType.RightBrace))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '}' after anonymous object properties");
            }

            return objExpr;
        }

        /// <summary>
        /// 解析数组初始化表达式: new Type[] { elem1, elem2, ... }
        /// </summary>
        private Expression ParseNewArrayExpression(string elementTypeName, int line, int column)
        {
            // 消费 [ 和 ]
            if (!Match(TokenType.LeftBracket))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '[' after type name in array creation");
            }

            if (!Match(TokenType.RightBracket))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected ']' after '[' in array creation");
            }

            // 必须有 { 初始化器
            if (!Match(TokenType.LeftBrace))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '{' to start array initializer");
            }

            var elements = new List<Expression>();

            if (!Check(TokenType.RightBrace))
            {
                do
                {
                    elements.Add(ParseExpression());
                } while (Match(TokenType.Comma));
            }

            if (!Match(TokenType.RightBrace))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '}' to end array initializer");
            }

            // 创建数组字面量表达式
            var arrayExpr = new ArrayLiteralExpression
            {
                Line = line,
                Column = column
            };
            arrayExpr.Elements.AddRange(elements);

            return arrayExpr;
        }

        #endregion

        #region Helper Methods

        private bool IsAtEnd()
        {
            return Peek().Type == TokenType.EOF;
        }

        private Token Peek()
        {
            return _tokens[_current];
        }

        private Token PeekNext()
        {
            if (_current + 1 >= _tokens.Count) return _tokens[_tokens.Count - 1]; // EOF
            return _tokens[_current + 1];
        }

        private Token Previous()
        {
            return _tokens[_current - 1];
        }

        private bool Check(TokenType type)
        {
            if (IsAtEnd()) return false;
            return Peek().Type == type;
        }

        private bool Match(TokenType type)
        {
            if (Check(type))
            {
                Advance();
                return true;
            }
            return false;
        }

        private Token Advance()
        {
            if (!IsAtEnd()) _current++;
            return Previous();
        }

        /// <summary>
        /// 检查当前位置是否是泛型方法调用模式: &lt;Identifier(.Identifier)*&gt;(
        /// </summary>
        private bool IsGenericMethodCall()
        {
            // 当前位置应该是 '<'，检查后续: Identifier (. Identifier)* > (
            if (_current + 2 >= _tokens.Count) return false;

            // <Identifier
            int lookAhead = _current + 1;
            if (_tokens[lookAhead].Type != TokenType.Identifier) return false;
            lookAhead++;

            // (. Identifier)*
            while (lookAhead + 1 < _tokens.Count &&
                   _tokens[lookAhead].Type == TokenType.Dot &&
                   _tokens[lookAhead + 1].Type == TokenType.Identifier)
            {
                lookAhead += 2;
            }

            // >
            if (lookAhead >= _tokens.Count || _tokens[lookAhead].Type != TokenType.Greater) return false;

            // 后面必须有 (
            if (lookAhead + 1 >= _tokens.Count || _tokens[lookAhead + 1].Type != TokenType.LeftParen) return false;

            return true;
        }

        /// <summary>
        /// 解析点分隔的类型名，如 "Rigidbody"、"UnityEngine.UI.Image" 或 "string"
        /// </summary>
        private string ParseDottedTypeName()
        {
            // 支持类型关键字（int, float, string, bool）或标识符
            if (!Check(TokenType.Identifier) && !Check(TokenType.Int) &&
                !Check(TokenType.Float) && !Check(TokenType.StringKeyword) && !Check(TokenType.Bool))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected type name");
            }

            var typeName = Advance().Value;

            // 支持 Namespace.Type 格式
            while (Match(TokenType.Dot))
            {
                if (!Check(TokenType.Identifier))
                {
                    throw new ScriptParseException(Peek().Line, Peek().Column,
                        "Expected identifier after '.' in type name");
                }
                typeName += "." + Advance().Value;
            }

            return typeName;
        }

        private void Expect(TokenType type, string message)
        {
            if (!Match(type))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column, message);
            }
        }

        #endregion
    }

    /// <summary>
    /// 语法分析异常
    /// </summary>
    public class ScriptParseException : Exception
    {
        public int Line { get; }
        public int Column { get; }

        public ScriptParseException(int line, int column, string message)
            : base(message)
        {
            Line = line;
            Column = column;
        }
    }
}
