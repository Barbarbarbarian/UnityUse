#nullable enable
using System.Collections.Generic;
using System.Linq;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.ScriptExecutor
{
    // Parser 的语句解析部分
    public partial class Parser
    {
        #region Statement Parsing

        private Statement ParseStatement()
        {
            // 函数声明检测（必须在 IsExplicitTypeDeclaration 之前）
            if (IsFunctionDeclaration())
            {
                return ParseFunctionDeclaration();
            }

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
        /// 检查当前 token 序列是否是函数声明
        /// <para>
        /// 匹配模式：
        /// - void/function Identifier(
        /// - TypeIdentifier Identifier(
        /// </para>
        /// </summary>
        private bool IsFunctionDeclaration()
        {
            var current = Peek();
            var next = PeekNext();

            // void/function FunctionName(
            if ((current.Type == TokenType.Void || current.Type == TokenType.Function) &&
                next.Type == TokenType.Identifier)
            {
                if (_current + 2 >= _tokens.Count) return false;
                return _tokens[_current + 2].Type == TokenType.LeftParen;
            }

            // TypeKeyword FunctionName( (int Add, float Scale, etc.)
            if (IsTypeKeyword(current.Type) && next.Type == TokenType.Identifier)
            {
                if (_current + 2 >= _tokens.Count) return false;
                return _tokens[_current + 2].Type == TokenType.LeftParen;
            }

            // TypeIdentifier FunctionName(
            if (current.Type == TokenType.Identifier && next.Type == TokenType.Identifier)
            {
                if (_current + 2 >= _tokens.Count) return false;
                return _tokens[_current + 2].Type == TokenType.LeftParen;
            }

            return false;
        }

        /// <summary>
        /// 解析函数声明
        /// </summary>
        private FunctionDeclaration ParseFunctionDeclaration()
        {
            var line = Peek().Line;
            var column = Peek().Column;

            // 1. 消费返回类型（void、function 或 Identifier）
            var returnType = Advance().Value;

            // 2. 消费函数名
            if (!Check(TokenType.Identifier))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected function name");
            }
            var name = Advance().Value;

            // 3. 消费 (
            if (!Match(TokenType.LeftParen))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '(' after function name");
            }

            // 4. 判断参数风格（typed 或 untyped）
            var parameters = new List<FunctionParameter>();
            if (!Check(TokenType.RightParen))
            {
                // 判断第一个参数的风格
                bool isTyped = IsTypedParameterStyle();

                // 5. 循环解析参数列表
                do
                {
                    parameters.Add(ParseFunctionParameter(isTyped, line, column));
                }
                while (Match(TokenType.Comma));
            }

            // 6. 消费 )
            if (!Match(TokenType.RightParen))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected ')' after parameter list");
            }

            // 7. 消费 {，调用 ParseBlock 解析函数体
            if (!Match(TokenType.LeftBrace))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '{' after function parameter list");
            }
            var body = ParseBlock();

            return new FunctionDeclaration
            {
                Line = line,
                Column = column,
                ReturnTypeName = returnType,
                Name = name,
                Parameters = parameters,
                Body = body
            };
        }

        /// <summary>
        /// 判断参数列表的风格：typed 还是 untyped
        /// <para>
        /// 查看参数列表前两个 token：
        /// - 如果是 (TypeKeyword Identifier 或 (Identifier Identifier（且第二个不是 ( 或 <）→ typed
        /// - 否则 → untyped
        /// </para>
        /// </summary>
        private bool IsTypedParameterStyle()
        {
            var first = Peek();
            var second = PeekNext();

            // (TypeKeyword Identifier → typed 风格
            if (IsTypeKeyword(first.Type) && second.Type == TokenType.Identifier)
            {
                return true;
            }

            // (Identifier Identifier → 需要进一步区分
            if (first.Type == TokenType.Identifier && second.Type == TokenType.Identifier)
            {
                return true;
            }

            // (Identifier < → 泛型类型参数 → typed 风格
            if (first.Type == TokenType.Identifier && second.Type == TokenType.Less)
            {
                return true;
            }

            // (Identifier < → 泛型类型参数 → typed 风格
            // 但实际上这种情况不太可能出现在第一个参数位置，因为泛型类型前不会只有 Identifier

            return false;
        }

        /// <summary>
        /// 检查 token 类型是否是类型关键字
        /// </summary>
        private static bool IsTypeKeyword(TokenType type)
        {
            return type == TokenType.Int || type == TokenType.Float ||
                   type == TokenType.StringKeyword || type == TokenType.Bool ||
                   type == TokenType.Void;
        }

        /// <summary>
        /// 解析单个函数参数
        /// </summary>
        private FunctionParameter ParseFunctionParameter(bool isTyped, int funcLine, int funcColumn)
        {
            if (isTyped)
            {
                // typed 风格：TypeAnnotation Identifier
                var typeName = ParseParameterTypeName();

                if (!Check(TokenType.Identifier))
                {
                    throw new ScriptParseException(Peek().Line, Peek().Column,
                        "Expected parameter name after type annotation");
                }
                var paramName = Advance().Value;

                return new FunctionParameter
                {
                    Name = paramName,
                    TypeName = typeName
                };
            }
            else
            {
                // untyped 风格：Identifier
                if (!Check(TokenType.Identifier))
                {
                    throw new ScriptParseException(Peek().Line, Peek().Column,
                        "Expected parameter name");
                }
                var paramName = Advance().Value;

                return new FunctionParameter
                {
                    Name = paramName,
                    TypeName = null
                };
            }
        }

        /// <summary>
        /// 解析参数的类型标注（支持关键字类型、标识符类型、泛型类型）
        /// <para>
        /// 在参数上下文中，&lt; 被安全地视为泛型括号而非比较运算符。
        /// </para>
        /// </summary>
        private string ParseParameterTypeName()
        {
            string typeName;

            // 关键字类型：int, float, string, bool
            if (IsTypeKeyword(Peek().Type))
            {
                typeName = Advance().Value;
            }
            else if (Check(TokenType.Identifier))
            {
                typeName = Advance().Value;
            }
            else
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected type annotation in parameter list");
            }

            // 支持泛型类型：List<string>, Dictionary<string, int> 等
            if (Check(TokenType.Less))
            {
                typeName += ParseGenericArguments();
            }

            // 支持点分隔类型：UnityEngine.Vector3 等
            while (Check(TokenType.Dot))
            {
                Advance(); // 消费 .
                if (Check(TokenType.Identifier))
                {
                    typeName += "." + Advance().Value;

                    // 泛型可能在点分隔后
                    if (Check(TokenType.Less))
                    {
                        typeName += ParseGenericArguments();
                    }
                }
                else
                {
                    break;
                }
            }

            return typeName;
        }

        /// <summary>
        /// 解析泛型参数列表（在参数上下文中安全地将 &lt; 视为泛型括号）
        /// </summary>
        private string ParseGenericArguments()
        {
            Advance(); // 消费 <
            var result = "<";

            int depth = 1;
            while (!IsAtEnd() && depth > 0)
            {
                if (Check(TokenType.Less))
                {
                    depth++;
                    Advance();
                    result += "<";
                }
                else if (Check(TokenType.Greater))
                {
                    depth--;
                    Advance();
                    result += ">";
                }
                else if (Check(TokenType.Identifier) || IsTypeKeyword(Peek().Type))
                {
                    result += Advance().Value;
                }
                else if (Check(TokenType.Comma))
                {
                    Advance();
                    result += ", ";
                }
                else if (Check(TokenType.Dot))
                {
                    Advance();
                    result += ".";
                }
                else
                {
                    result += Advance().Value;
                }
            }

            return result;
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

            Expression? initializer = null;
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

            Expression? initializer = null;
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

            // null 合并赋值 (??=) — 解糖为 target = target ?? value
            if (Match(TokenType.QuestionQuestionEqual))
            {
                var rightValue = ParseExpression();
                var binaryExpr = new BinaryExpression
                {
                    Line = expr.Line,
                    Column = expr.Column,
                    Left = expr,
                    Operator = TokenType.QuestionQuestion,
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
            Statement? elseBranch = null;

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

            Statement? initializer = null;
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

            Expression? condition = null;
            if (!Check(TokenType.Semicolon))
            {
                condition = ParseExpression();
            }
            Match(TokenType.Semicolon);

            Statement? iterator = null;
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

            // 支持 var 或显式类型标注（类型标注为装饰性，运行时忽略）
            string? typeName = null;
            if (Match(TokenType.Var))
            {
                // var 风格：foreach (var x in ...)
            }
            else if (IsTypeKeyword(Peek().Type) || Check(TokenType.Identifier))
            {
                // 显式类型风格：foreach (Transform child in ...)
                typeName = ParseParameterTypeName();
            }
            else
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected 'var' or type name in foreach");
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
                TypeName = typeName,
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
            Expression? value = null;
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
    }
}
