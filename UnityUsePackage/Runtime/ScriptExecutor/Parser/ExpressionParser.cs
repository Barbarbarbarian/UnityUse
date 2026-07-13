#nullable enable
using System;
using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.ScriptExecutor
{
    // Parser 的表达式解析部分
    public partial class Parser
    {
        #region Expression Parsing

        private Expression ParseExpression()
        {
            return ParseAssignmentExpression();
        }

        /// <summary>
        /// 解析赋值表达式 (a = b)
        /// <para>赋值表达式是右结合的：a = b = c 解析为 a = (b = c)</para>
        /// </summary>
        private Expression ParseAssignmentExpression()
        {
            var expr = ParseConditionalExpression();

            if (Match(TokenType.Equal))
            {
                var value = ParseAssignmentExpression(); // 右结合，递归调用
                return new AssignmentExpression
                {
                    Line = expr.Line,
                    Column = expr.Column,
                    Target = expr,
                    Value = value
                };
            }

            return expr;
        }

        /// <summary>
        /// 解析三元条件表达式 (condition ? true : false)
        /// </summary>
        private Expression ParseConditionalExpression()
        {
            var condition = ParseNullCoalescingExpression();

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

        private Expression ParseNullCoalescingExpression()
        {
            var left = ParseOrExpression();
            while (Match(TokenType.QuestionQuestion))
            {
                var right = ParseOrExpression();
                left = new BinaryExpression
                {
                    Line = Previous().Line,
                    Column = Previous().Column,
                    Left = left,
                    Operator = TokenType.QuestionQuestion,
                    Right = right
                };
            }
            return left;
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
                // 支持标识符和类型关键字（int, float, string, bool）作为类型名
                // 也支持完全限定类型名（如 UnityUse.Test.Dummies.DummyInterface）
                string typeName;
                if (Check(TokenType.Identifier))
                {
                    typeName = ParseDottedTypeName();
                }
                else if (Check(TokenType.Int) || Check(TokenType.Float) ||
                         Check(TokenType.StringKeyword) || Check(TokenType.Bool))
                {
                    typeName = Advance().Value;
                }
                else
                {
                    throw new ScriptParseException(Peek().Line, Peek().Column,
                        "Expected type name after 'as'");
                }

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
                if (Match(TokenType.QuestionDot))
                {
                    if (!Check(TokenType.Identifier))
                    {
                        var prev = Previous();
                        throw new ScriptParseException(prev.Line, prev.Column + prev.Value.Length,
                            "Expected member name after '?.'");
                    }
                    var memberName = Advance().Value;

                    string? typeArg = null;
                    if (Check(TokenType.Less) && IsGenericMethodCall())
                    {
                        Advance(); // 消费 <
                        typeArg = ParseDottedTypeName();
                        if (!Match(TokenType.Greater))
                            throw new ScriptParseException(Peek().Line, Peek().Column,
                                "Expected '>' after type argument");
                    }

                    if (Match(TokenType.LeftParen))
                    {
                        var args = new List<Expression>();
                        if (!Check(TokenType.RightParen))
                        {
                            do { args.Add(ParseExpression()); } while (Match(TokenType.Comma));
                        }
                        if (!Match(TokenType.RightParen))
                            throw new ScriptParseException(Peek().Line, Peek().Column,
                                "Expected ')' after arguments");
                        expr = new MethodCallExpression
                        {
                            Line = expr.Line, Column = expr.Column,
                            Target = expr, MethodName = memberName, TypeArgument = typeArg,
                            IsConditional = true
                        };
                        ((MethodCallExpression)expr).Arguments.AddRange(args);
                    }
                    else
                    {
                        expr = new MemberAccessExpression
                        {
                            Line = expr.Line, Column = expr.Column,
                            Target = expr, MemberName = memberName,
                            IsConditional = true
                        };
                    }
                }
                else if (Match(TokenType.Dot))
                {
                    if (!Check(TokenType.Identifier))
                    {
                        var prev = Previous();
                        throw new ScriptParseException(prev.Line, prev.Column + prev.Value.Length,
                            "Expected member name after '.'");
                    }
                    var memberName = Advance().Value;

                    // 检查是否是泛型方法调用 <Type>（需 lookahead 区分比较运算符）
                    string? typeArg = null;
                    if (Check(TokenType.Less) && IsGenericMethodCall())
                    {
                        Advance(); // 消费 <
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
                        Target = null!,
                        MethodName = identExpr?.Name ?? string.Empty,
                        TypeArgument = typeArg
                    };
                    ((MethodCallExpression)expr).Arguments.AddRange(args);
                }
                else if (Check(TokenType.Less) && IsGenericTypeReference())
                {
                    // 泛型类型引用访问（如 DBTableBase<NumericData>.Table、List<int>.Count）
                    // 以及带命名空间的（如 System.Collections.Generic.Comparer<string>.Default）
                    // <T> 后跟 . 或 [ 而非 (，用 IsGenericTypeReference 区分
                    Advance(); // 消费 <

                    var typeArg = ParseDottedTypeName();

                    if (!Match(TokenType.Greater))
                    {
                        throw new ScriptParseException(Peek().Line, Peek().Column,
                            "Expected '>' after type argument");
                    }

                    // 把泛型类型参数附加到表达式上
                    // 后续的 . / [ 由 MemberAccess / IndexerAccess 正常处理
                    if (expr is IdentifierExpression identExpr)
                    {
                        identExpr.TypeArgument = typeArg;
                    }
                    else if (expr is MemberAccessExpression memberExpr)
                    {
                        memberExpr.TypeArgument = typeArg;
                    }
                    // 其他类型理论上不会到这里（IsGenericTypeReference 已保证前驱是标识符链）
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
                        Target = null!,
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

            // 括号表达式或类型转换 (Type)expr
            if (Match(TokenType.LeftParen))
            {
                // 尝试解析为类型转换 (Type)expr
                if (TryParseCastExpression(out var castExpr))
                {
                    return castExpr!;
                }

                // 回退到普通括号表达式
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
        /// 解析数组创建表达式:
        /// - new Type[size] - 固定/变量大小数组（无初始化器）
        /// - new Type[] { ... } - 隐式大小数组（带初始化器）
        /// - new Type[size] { ... } - 指定大小数组（带初始化器）
        /// </summary>
        private Expression ParseNewArrayExpression(string elementTypeName, int line, int column)
        {
            // 消费 [
            if (!Match(TokenType.LeftBracket))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected '[' after type name in array creation");
            }

            // 解析大小表达式（可以是变量、常量或表达式）
            // 如果下一个是 ]，则为隐式大小（必须有初始化器）
            Expression? sizeExpr = null;
            if (!Check(TokenType.RightBracket))
            {
                sizeExpr = ParseExpression();
            }

            // 消费 ]
            if (!Match(TokenType.RightBracket))
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Expected ']' after array size expression");
            }

            // 检查是否有初始化器 { ... }
            List<Expression>? initializers = null;
            if (Match(TokenType.LeftBrace))
            {
                initializers = new List<Expression>();

                if (!Check(TokenType.RightBrace))
                {
                    do
                    {
                        initializers.Add(ParseExpression());
                    } while (Match(TokenType.Comma));
                }

                if (!Match(TokenType.RightBrace))
                {
                    throw new ScriptParseException(Peek().Line, Peek().Column,
                        "Expected '}' to end array initializer");
                }
            }

            // 如果没有大小表达式且没有初始化器，报错
            if (sizeExpr == null && initializers == null)
            {
                throw new ScriptParseException(Peek().Line, Peek().Column,
                    "Array creation must have either a size expression or an initializer");
            }

            // 如果只有初始化器（隐式大小），使用 ArrayLiteralExpression 保持向后兼容
            if (sizeExpr == null && initializers != null)
            {
                var arrayExpr = new ArrayLiteralExpression
                {
                    Line = line,
                    Column = column
                };
                arrayExpr.Elements.AddRange(initializers);
                return arrayExpr;
            }

            // 有大小表达式，创建 NewArrayExpression
            var newArrayExpr = new NewArrayExpression
            {
                Line = line,
                Column = column,
                ElementTypeName = elementTypeName,
                SizeExpression = sizeExpr
            };

            if (initializers != null)
            {
                newArrayExpr.Initializers.AddRange(initializers);
            }

            return newArrayExpr;
        }

        /// <summary>
        /// 尝试解析类型转换表达式 (Type)expr
        /// <para>
        /// 需要区分：
        /// - (expression) - 括号表达式
        /// - (Type)expression - 类型转换
        /// </para>
        /// <para>
        /// 判断策略：
        /// 1. 检查 ( 后是否是类型名（标识符或类型关键字）
        /// 2. 如果是，检查后面是否紧跟着 )
        /// 3. 如果是，检查 ) 后是否是有效的表达式起始 token
        /// 4. 如果都满足，则为类型转换；否则为括号表达式
        /// </para>
        /// </summary>
        private bool TryParseCastExpression(out CastExpression? castExpr)
        {
            castExpr = null;
            // 必须在任何检查之前保存位置，以便在早期返回时恢复
            int savedCurrent = _current;
            int line = Previous().Line;
            int column = Previous().Column;

            // 检查是否是类型名（标识符或类型关键字）
            if (!IsTypeNameStart())
            {
                _current = savedCurrent;
                return false;
            }

            // 解析类型名
            string typeName = ParseCastTypeName();
            if (string.IsNullOrEmpty(typeName))
            {
                _current = savedCurrent;
                return false;
            }

            // 检查是否紧跟着 )
            if (!Check(TokenType.RightParen))
            {
                _current = savedCurrent;
                return false;
            }

            Advance(); // 消费 )

            // 检查 ) 后是否是有效的表达式起始 token
            if (!IsExpressionStart())
            {
                _current = savedCurrent;
                return false;
            }

            // 解析目标表达式（使用一元表达式以支持嵌套类型转换）
            var expr = ParseUnaryExpression();

            castExpr = new CastExpression
            {
                Line = line,
                Column = column,
                TypeName = typeName,
                Expression = expr
            };
            return true;
        }

        /// <summary>
        /// 检查当前 token 是否是类型名的起始（标识符或类型关键字）
        /// </summary>
        private bool IsTypeNameStart()
        {
            return Check(TokenType.Identifier) ||
                   Check(TokenType.Int) ||
                   Check(TokenType.Float) ||
                   Check(TokenType.StringKeyword) ||
                   Check(TokenType.Bool);
        }

        /// <summary>
        /// 解析类型转换中的类型名（支持简单类型、完全限定类型名和泛型类型）
        /// </summary>
        private string ParseCastTypeName()
        {
            string typeName = "";

            // 第一个标识符或类型关键字
            if (Check(TokenType.Identifier))
            {
                typeName = ParseDottedTypeName();  // 支持完全限定类型名
            }
            else if (Check(TokenType.Int) || Check(TokenType.Float) ||
                     Check(TokenType.StringKeyword) || Check(TokenType.Bool))
            {
                typeName = Advance().Value;
            }
            else
            {
                return typeName;
            }

            // 支持泛型类型: List<int>, Dictionary<string, int>
            if (Check(TokenType.Less))
            {
                typeName += ParseGenericTypeArguments();
            }

            return typeName;
        }

        /// <summary>
        /// 解析泛型类型参数 &lt;T1, T2, ...&gt;
        /// </summary>
        private string ParseGenericTypeArguments()
        {
            if (!Check(TokenType.Less)) return "";

            var result = "<";
            Advance(); // 消费 <

            // 解析第一个类型参数
            result += ParseCastTypeName();

            // 解析后续类型参数
            while (Check(TokenType.Comma))
            {
                Advance(); // 消费 ,
                result += ", ";
                result += ParseCastTypeName();
            }

            if (!Check(TokenType.Greater))
            {
                return ""; // 解析失败
            }

            result += ">";
            Advance(); // 消费 >
            return result;
        }

        /// <summary>
        /// 检查当前 token 是否是有效表达式的起始
        /// </summary>
        private bool IsExpressionStart()
        {
            return Check(TokenType.Number) ||
                   Check(TokenType.StringLiteral) ||
                   Check(TokenType.InterpolatedString) ||
                   Check(TokenType.Boolean) ||
                   Check(TokenType.Null) ||
                   Check(TokenType.New) ||
                   Check(TokenType.LeftParen) ||
                   Check(TokenType.Identifier) ||
                   Check(TokenType.Int) ||
                   Check(TokenType.Float) ||
                   Check(TokenType.StringKeyword) ||
                   Check(TokenType.Bool) ||
                   Check(TokenType.Bang) ||
                   Check(TokenType.Minus) ||
                   Check(TokenType.PlusPlus) ||
                   Check(TokenType.MinusMinus);
        }

        #endregion
    }
}
