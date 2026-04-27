using System;
using System.Collections.Generic;
using System.Text;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 词法分析器
    /// </summary>
    public class Lexer
    {
        private readonly string _source;
        private int _position;
        private int _line;
        private int _column;
        private readonly List<Token> _tokens;

        public Lexer(string source)
        {
            _source = source ?? string.Empty;
            _position = 0;
            _line = 1;
            _column = 1;
            _tokens = new List<Token>();
        }

        /// <summary>
        /// 将源代码转换为 Token 列表
        /// </summary>
        public List<Token> Tokenize()
        {
            while (!IsAtEnd())
            {
                SkipWhitespaceAndComments();
                if (IsAtEnd()) break;

                ScanToken();
            }

            _tokens.Add(new Token(TokenType.EOF, string.Empty, _line, _column));
            return _tokens;
        }

        private bool IsAtEnd()
        {
            return _position >= _source.Length;
        }

        private char Peek()
        {
            if (IsAtEnd()) return '\0';
            return _source[_position];
        }

        private char PeekNext()
        {
            if (_position + 1 >= _source.Length) return '\0';
            return _source[_position + 1];
        }

        private char Advance()
        {
            char c = _source[_position];
            _position++;
            if (c == '\n')
            {
                _line++;
                _column = 1;
            }
            else
            {
                _column++;
            }
            return c;
        }

        private bool Match(char expected)
        {
            if (IsAtEnd() || _source[_position] != expected) return false;
            Advance();
            return true;
        }

        private void SkipWhitespaceAndComments()
        {
            while (!IsAtEnd())
            {
                char c = Peek();
                switch (c)
                {
                    case ' ':
                    case '\t':
                    case '\r':
                    case '\n':
                        Advance();
                        break;
                    case '/':
                        if (PeekNext() == '/')
                        {
                            // 单行注释
                            while (!IsAtEnd() && Peek() != '\n') Advance();
                        }
                        else if (PeekNext() == '*')
                        {
                            // 多行注释
                            Advance(); Advance(); // 消费 /*
                            while (!IsAtEnd())
                            {
                                if (Peek() == '*' && PeekNext() == '/')
                                {
                                    Advance(); Advance(); // 消费 */
                                    break;
                                }
                                Advance();
                            }
                        }
                        else
                        {
                            return;
                        }
                        break;
                    default:
                        return;
                }
            }
        }

        private void ScanToken()
        {
            int startLine = _line;
            int startColumn = _column;
            char c = Advance();

            switch (c)
            {
                // 单字符 Token
                case '(': AddToken(TokenType.LeftParen, startLine, startColumn); break;
                case ')': AddToken(TokenType.RightParen, startLine, startColumn); break;
                case '{': AddToken(TokenType.LeftBrace, startLine, startColumn); break;
                case '}': AddToken(TokenType.RightBrace, startLine, startColumn); break;
                case '[': AddToken(TokenType.LeftBracket, startLine, startColumn); break;
                case ']': AddToken(TokenType.RightBracket, startLine, startColumn); break;
                case ',': AddToken(TokenType.Comma, startLine, startColumn); break;
                case '.': AddToken(TokenType.Dot, startLine, startColumn); break;
                case ';': AddToken(TokenType.Semicolon, startLine, startColumn); break;
                case ':': AddToken(TokenType.Colon, startLine, startColumn); break;
                case '?':
                    if (Match('.'))
                        AddToken(TokenType.QuestionDot, startLine, startColumn);
                    else if (Match('?'))
                    {
                        if (Match('='))
                            AddToken(TokenType.QuestionQuestionEqual, startLine, startColumn);
                        else
                            AddToken(TokenType.QuestionQuestion, startLine, startColumn);
                    }
                    else
                        AddToken(TokenType.Question, startLine, startColumn);
                    break;

                // 运算符
                case '+':
                    if (Match('+'))
                        AddToken(TokenType.PlusPlus, startLine, startColumn);
                    else if (Match('='))
                        AddToken(TokenType.PlusEqual, startLine, startColumn);
                    else
                        AddToken(TokenType.Plus, startLine, startColumn);
                    break;
                case '-':
                    if (Match('-'))
                        AddToken(TokenType.MinusMinus, startLine, startColumn);
                    else if (Match('='))
                        AddToken(TokenType.MinusEqual, startLine, startColumn);
                    else
                        AddToken(TokenType.Minus, startLine, startColumn);
                    break;
                case '*':
                    if (Match('='))
                        AddToken(TokenType.StarEqual, startLine, startColumn);
                    else
                        AddToken(TokenType.Asterisk, startLine, startColumn);
                    break;
                case '%':
                    if (Match('='))
                        AddToken(TokenType.PercentEqual, startLine, startColumn);
                    else
                        AddToken(TokenType.Percent, startLine, startColumn);
                    break;

                case '/':
                    // 检查是否是注释（已在 SkipWhitespaceAndComments 中处理）
                    // 这里只有单个 / 会到达
                    if (Match('='))
                        AddToken(TokenType.SlashEqual, startLine, startColumn);
                    else
                        AddToken(TokenType.Slash, startLine, startColumn);
                    break;

                case '=':
                    AddToken(Match('=') ? TokenType.EqualEqual : TokenType.Equal, startLine, startColumn);
                    break;
                case '!':
                    AddToken(Match('=') ? TokenType.BangEqual : TokenType.Bang, startLine, startColumn);
                    break;
                case '<':
                    AddToken(Match('=') ? TokenType.LessEqual : TokenType.Less, startLine, startColumn);
                    break;
                case '>':
                    AddToken(Match('=') ? TokenType.GreaterEqual : TokenType.Greater, startLine, startColumn);
                    break;
                case '&':
                    if (Match('&'))
                        AddToken(TokenType.AmpersandAmpersand, startLine, startColumn);
                    else
                        AddToken(TokenType.Unknown, startLine, startColumn);
                    break;
                case '|':
                    if (Match('|'))
                        AddToken(TokenType.PipePipe, startLine, startColumn);
                    else
                        AddToken(TokenType.Unknown, startLine, startColumn);
                    break;

                // 字符串
                case '"':
                    ScanString(startLine, startColumn);
                    break;

                // 插值字符串 $"
                case '$':
                    if (Peek() == '"')
                    {
                        Advance(); // 消费 "
                        ScanInterpolatedString(startLine, startColumn);
                    }
                    else
                    {
                        AddToken(TokenType.Unknown, startLine, startColumn, c.ToString());
                    }
                    break;

                default:
                    if (char.IsDigit(c))
                    {
                        ScanNumber(startLine, startColumn);
                    }
                    else if (char.IsLetter(c) || c == '_')
                    {
                        ScanIdentifier(startLine, startColumn);
                    }
                    else
                    {
                        AddToken(TokenType.Unknown, startLine, startColumn, c.ToString());
                    }
                    break;
            }
        }

        private void ScanString(int startLine, int startColumn)
        {
            var sb = new StringBuilder();
            while (!IsAtEnd() && Peek() != '"')
            {
                if (Peek() == '\n')
                {
                    // 字符串中不允许换行
                    break;
                }
                if (Peek() == '\\')
                {
                    Advance();
                    if (!IsAtEnd())
                    {
                        char escaped = Advance();
                        switch (escaped)
                        {
                            case 'n': sb.Append('\n'); break;
                            case 't': sb.Append('\t'); break;
                            case 'r': sb.Append('\r'); break;
                            case '\\': sb.Append('\\'); break;
                            case '"': sb.Append('"'); break;
                            default: sb.Append(escaped); break;
                        }
                    }
                }
                else
                {
                    sb.Append(Advance());
                }
            }

            if (IsAtEnd() || Peek() != '"')
            {
                // 未闭合的字符串
                AddToken(TokenType.StringLiteral, startLine, startColumn, sb.ToString());
            }
            else
            {
                Advance(); // 闭合引号
                AddToken(TokenType.StringLiteral, startLine, startColumn, sb.ToString());
            }
        }

        /// <summary>
        /// 扫描插值字符串 $"..."
        /// 将解析为一系列 token：文本段和表达式段
        /// </summary>
        private void ScanInterpolatedString(int startLine, int startColumn)
        {
            // 使用特殊格式存储插值字符串：
            // 第一个 token 是 InterpolatedString，值是第一个文本段
            // 后面跟着表达式 tokens
            // 最后是 InterpolatedStringEnd，值是最后一个文本段

            var sb = new StringBuilder();

            while (!IsAtEnd())
            {
                if (Peek() == '"')
                {
                    // 字符串结束
                    Advance(); // 消费闭合引号
                    AddToken(TokenType.InterpolatedString, startLine, startColumn, sb.ToString());
                    return;
                }

                if (Peek() == '{')
                {
                    // 保存当前文本段
                    AddToken(TokenType.InterpolatedString, startLine, startColumn, sb.ToString());
                    sb.Clear();

                    Advance(); // 消费 {

                    // 检查是否是转义的 {{
                    if (Peek() == '{')
                    {
                        Advance();
                        sb.Append('{');
                        continue;
                    }

                    // 解析嵌入表达式，需要匹配 {}
                    int braceDepth = 1;
                    var exprBuilder = new StringBuilder();

                    while (!IsAtEnd() && braceDepth > 0)
                    {
                        char c = Peek();
                        if (c == '{')
                        {
                            braceDepth++;
                            exprBuilder.Append(Advance());
                        }
                        else if (c == '}')
                        {
                            braceDepth--;
                            if (braceDepth > 0)
                            {
                                exprBuilder.Append(Advance());
                            }
                            else
                            {
                                Advance(); // 消费匹配的 }
                            }
                        }
                        else if (c == '"')
                        {
                            // 表达式中的字符串字面量
                            Advance();
                            exprBuilder.Append('"');
                            while (!IsAtEnd() && Peek() != '"')
                            {
                                if (Peek() == '\\')
                                {
                                    exprBuilder.Append(Advance());
                                    if (!IsAtEnd()) exprBuilder.Append(Advance());
                                }
                                else
                                {
                                    exprBuilder.Append(Advance());
                                }
                            }
                            if (!IsAtEnd())
                            {
                                Advance(); // 消费闭合引号
                                exprBuilder.Append('"');
                            }
                        }
                        else
                        {
                            exprBuilder.Append(Advance());
                        }
                    }

                    // 将表达式作为独立的 tokens 添加
                    // 使用特殊标记：在表达式前加一个特殊的 StringLiteral 作为分隔符
                    var exprSource = exprBuilder.ToString().Trim();
                    if (!string.IsNullOrEmpty(exprSource))
                    {
                        // 递归词法分析表达式
                        var subLexer = new Lexer(exprSource);
                        var subTokens = subLexer.Tokenize();

                        // 添加一个标记 token 表示表达式开始
                        AddToken(TokenType.LeftBrace, startLine, startColumn, "{");

                        // 添加子 tokens（跳过 EOF），并调整行号
                        // 子词法分析器从行1开始，需要调整为插值字符串的实际行号
                        int lineOffset = startLine - 1;
                        foreach (var token in subTokens)
                        {
                            if (token.Type != TokenType.EOF)
                            {
                                // 调整行号：子 token 的行号 + 偏移量
                                // Token 构造函数参数顺序: (TokenType type, string value, int line, int column)
                                var adjustedToken = new Token(
                                    token.Type,
                                    token.Value,
                                    token.Line + lineOffset,
                                    token.Column
                                );
                                _tokens.Add(adjustedToken);
                            }
                        }

                        // 添加一个标记 token 表示表达式结束
                        AddToken(TokenType.RightBrace, startLine, startColumn, "}");
                    }
                }
                else if (Peek() == '\\' && PeekNext() == '"')
                {
                    // 转义的引号
                    Advance();
                    Advance();
                    sb.Append('"');
                }
                else if (Peek() == '\n')
                {
                    // 插值字符串允许换行
                    sb.Append(Advance());
                }
                else
                {
                    sb.Append(Advance());
                }
            }

            // 未闭合的插值字符串
            AddToken(TokenType.InterpolatedString, startLine, startColumn, sb.ToString());
        }

        private void ScanNumber(int startLine, int startColumn)
        {
            int startPos = _position - 1;
            while (!IsAtEnd() && char.IsDigit(Peek())) Advance();

            // 浮点数
            if (!IsAtEnd() && Peek() == '.' && char.IsDigit(PeekNext()))
            {
                Advance(); // 消费小数点
                while (!IsAtEnd() && char.IsDigit(Peek())) Advance();
            }

            // 科学计数法 (支持 1e10 和 1.5e10)
            if (!IsAtEnd() && (Peek() == 'e' || Peek() == 'E'))
            {
                Advance();
                if (!IsAtEnd() && (Peek() == '+' || Peek() == '-')) Advance();
                while (!IsAtEnd() && char.IsDigit(Peek())) Advance();
            }

            // 后缀 f
            if (!IsAtEnd() && (Peek() == 'f' || Peek() == 'F'))
            {
                Advance();
            }

            string numberStr = _source.Substring(startPos, _position - startPos);
            AddToken(TokenType.Number, startLine, startColumn, numberStr);
        }

        private void ScanIdentifier(int startLine, int startColumn)
        {
            int startPos = _position - 1;
            while (!IsAtEnd() && (char.IsLetterOrDigit(Peek()) || Peek() == '_')) Advance();

            string text = _source.Substring(startPos, _position - startPos);

            // 检查是否是关键字
            if (Keywords.TryGetKeyword(text, out TokenType type))
            {
                AddToken(type, startLine, startColumn, text);
            }
            else
            {
                AddToken(TokenType.Identifier, startLine, startColumn, text);
            }
        }

        private void AddToken(TokenType type, int line, int column, string value = null)
        {
            _tokens.Add(new Token(type, value ?? string.Empty, line, column));
        }
    }
}
