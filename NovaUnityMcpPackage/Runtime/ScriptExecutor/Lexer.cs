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
                case '?': AddToken(TokenType.Question, startLine, startColumn); break;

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
