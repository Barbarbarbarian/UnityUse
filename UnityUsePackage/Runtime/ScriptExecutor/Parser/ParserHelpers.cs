using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast;

namespace UnityUse.ScriptExecutor
{
    // Parser 的辅助方法部分
    public partial class Parser
    {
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
            if (_current + 1 >= _tokens.Count)
            {
                return _tokens[_current];
            }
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

        private bool Match(params TokenType[] types)
        {
            foreach (var type in types)
            {
                if (Check(type))
                {
                    Advance();
                    return true;
                }
            }
            return false;
        }

        private Token Advance()
        {
            if (!IsAtEnd()) _current++;
            return Previous();
        }

        private bool IsGenericMethodCall()
        {
            // 检查是否是泛型方法调用: identifier<Type>(
            // 需要回溯检查: 当前是 <，前面是标识符，后面是类型，再后面是 (
            int savedCurrent = _current;

            if (!Check(TokenType.Less)) return false;

            Advance(); // 消费 <

            // 解析类型名
            int depth = 1;
            int maxDepth = 10; // 防止无限循环
            bool foundClosing = false;

            while (!IsAtEnd() && depth > 0 && maxDepth-- > 0)
            {
                if (Check(TokenType.Less))
                {
                    depth++;
                }
                else if (Check(TokenType.Greater))
                {
                    depth--;
                    if (depth == 0)
                    {
                        foundClosing = true;
                    }
                }
                Advance();
            }

            bool isGenericCall = foundClosing && Check(TokenType.LeftParen);

            // 恢复位置
            _current = savedCurrent;
            return isGenericCall;
        }

        /// <summary>
        /// 检查是否是泛型类型引用访问: identifier<Type>. 或 identifier<Type>[
        /// （如 DBTableBase<NumericData>.Table、List<int>.Count）
        /// 与 IsGenericMethodCall 的区别：后者要求 > 后跟 (，这里要求 > 后跟 . 或 [
        /// </summary>
        private bool IsGenericTypeReference()
        {
            int savedCurrent = _current;

            if (!Check(TokenType.Less)) return false;

            Advance(); // 消费 <

            int depth = 1;
            int maxDepth = 10;
            bool foundClosing = false;

            while (!IsAtEnd() && depth > 0 && maxDepth-- > 0)
            {
                if (Check(TokenType.Less))
                    depth++;
                else if (Check(TokenType.Greater))
                {
                    depth--;
                    if (depth == 0)
                        foundClosing = true;
                }
                Advance();
            }

            // > 后跟 . 或 ?. 或 [ 才是泛型类型引用
            bool isTypeRef = foundClosing &&
                (Check(TokenType.Dot) || Check(TokenType.QuestionDot) || Check(TokenType.LeftBracket));

            _current = savedCurrent;
            return isTypeRef;
        }

        private string ParseDottedTypeName()
        {
            string typeName = "";

            // 第一个标识符或类型关键字 (int, float, string, bool)
            if (Check(TokenType.Identifier))
            {
                typeName = Advance().Value;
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

            // 后续的 .Identifier
            while (Check(TokenType.Dot))
            {
                Advance(); // 消费 .
                if (Check(TokenType.Identifier))
                {
                    typeName += "." + Advance().Value;
                }
                else
                {
                    break;
                }
            }

            return typeName;
        }

        private Token Expect(TokenType type, string message)
        {
            if (Check(type)) return Advance();
            throw new ScriptParseException(Peek().Line, Peek().Column, message);
        }

        #endregion
    }
}
