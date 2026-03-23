using System;
using System.Collections.Generic;
using UnityUse.ScriptExecutor.Ast;
using UnityUse.ScriptExecutor.Models;

namespace UnityUse.ScriptExecutor
{
    /// <summary>
    /// 语法分析器
    /// </summary>
    public partial class Parser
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
                    _parseResult.AddError(ex.Line, ex.Column, ex.Message);
                    Synchronize();
                }
                catch (Exception ex)
                {
                    _parseResult.AddError(Peek().Line, Peek().Column, ex.Message);
                    Synchronize();
                }
            }

            _parseResult.Program = program;
            return _parseResult;
        }

        /// <summary>
        /// 错误恢复：跳过 token 直到遇到语句边界
        /// </summary>
        private void Synchronize()
        {
            Advance();

            while (!IsAtEnd())
            {
                // 分号表示语句结束
                if (Previous().Type == TokenType.Semicolon)
                {
                    return;
                }

                // 关键字表示新语句开始
                switch (Peek().Type)
                {
                    case TokenType.Var:
                    case TokenType.If:
                    case TokenType.For:
                    case TokenType.Foreach:
                    case TokenType.While:
                    case TokenType.Break:
                    case TokenType.Continue:
                    case TokenType.Return:
                    case TokenType.Using:
                        return;
                }

                Advance();
            }
        }
    }
}
