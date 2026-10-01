#nullable enable
using System;
using System.Collections.Generic;
using Antlr4.Runtime;
using Antlr4.Runtime.Misc;
using AstProgram = UnityUse.ScriptExecutor.Ast.Program;
using UnityUse.ScriptExecutor.Antlr.Gen;

namespace UnityUse.ScriptExecutor.Antlr
{
    /// <summary>One parse error from the ANTLR pipeline (1-based line/column).</summary>
    public sealed class AntlrParseError
    {
        public int Line;
        public int Column;
        public string Message = "";

        public override string ToString() => $"L{Line}:{Column} {Message}";
    }

    /// <summary>
    /// Drives the ANTLR lexer/parser for UCMD and builds the legacy AST via
    /// <see cref="AntlrAstBuilder"/>. Any lexer error, syntax error or builder
    /// error is collected; a non-empty error list means parse failure.
    /// </summary>
    public static class AntlrDriver
    {
        public static (AstProgram? program, List<AntlrParseError> errors) Parse(string source)
        {
            var errors = new List<AntlrParseError>();
            try
            {
                var input = new AntlrInputStream(source);
                var lexer = new Antlr.Gen.UcmdLexer(input);
                lexer.RemoveErrorListeners();
                lexer.AddErrorListener(new CollectingErrorListener(errors));

                var tokens = new CommonTokenStream(lexer);
                var parser = new Antlr.Gen.UcmdParser(tokens);
                parser.RemoveErrorListeners();
                parser.AddErrorListener(new CollectingErrorListener(errors));
                parser.ErrorHandler = new LegacyPositionErrorStrategy(errors);

                var tree = parser.program();

                AstProgram? program = null;
                if (errors.Count == 0)
                {
                    var builder = new AntlrAstBuilder(tokens, source, errors);
                    program = builder.BuildProgram(tree);
                    // 降级备注(catch/throw 丢弃)随 Program 带出,消费方并入 llm_hints
                    if (program != null && builder.CompilerNotes.Count > 0)
                    {
                        foreach (var note in builder.CompilerNotes)
                            program.CompilerNotes.Add(note);
                    }
                }

                return (errors.Count == 0 ? program : null, errors);
            }
            catch (Exception ex)
            {
                // e.g. lexer mode-stack underflow on an unbalanced '}'
                errors.Add(new AntlrParseError { Line = 0, Column = 0, Message = ex.GetType().Name + ": " + ex.Message });
                return (null, errors);
            }
        }

        private sealed class CollectingErrorListener : IAntlrErrorListener<IToken>, IAntlrErrorListener<int>
        {
            private readonly List<AntlrParseError> _errors;
            public CollectingErrorListener(List<AntlrParseError> errors) { _errors = errors; }

            public void SyntaxError(
                System.IO.TextWriter output, IRecognizer recognizer, IToken offendingSymbol,
                int line, int charPositionInLine, string msg, RecognitionException e)
            {
                _errors.Add(new AntlrParseError { Line = line, Column = charPositionInLine + 1, Message = msg });
            }

            public void SyntaxError(
                System.IO.TextWriter output, IRecognizer recognizer, int offendingSymbol,
                int line, int charPositionInLine, string msg, RecognitionException e)
            {
                _errors.Add(new AntlrParseError { Line = line, Column = charPositionInLine + 1, Message = msg });
            }
        }

        /// <summary>
        /// Reports missing-token errors at the end of the previous token,
        /// matching the legacy "Expected ';' after expression" positions.
        /// Recovery behavior is unchanged from DefaultErrorStrategy.
        /// </summary>
        private sealed class LegacyPositionErrorStrategy : DefaultErrorStrategy
        {
            private readonly List<AntlrParseError> _errors;
            public LegacyPositionErrorStrategy(List<AntlrParseError> errors) { _errors = errors; }

            protected override void ReportMissingToken(Antlr4.Runtime.Parser recognizer)
            {
                if (InErrorRecoveryMode(recognizer)) return;
                BeginErrorCondition(recognizer);

                var expectedSet = GetExpectedTokens(recognizer);
                var expected = expectedSet.ToArray();
                var exp = ExpectedText(expectedSet, recognizer.Vocabulary);

                // Legacy Expect()-style checks ('(' and identifier names) report at
                // the current token; "Expected ';'/')' after ..." style errors
                // report at the end of the previously consumed token.
                if (expected.Length == 1 && (expected[0] == UcmdParser.IDENTIFIER || expected[0] == UcmdParser.LPAREN))
                {
                    var cur = recognizer.CurrentToken;
                    _errors.Add(new AntlrParseError
                    {
                        Line = cur.Line,
                        Column = cur.Column + 1,
                        Message = $"Expected {exp}, got {GetTokenErrorDisplay(cur)}"
                    });
                    return;
                }

                var (line, column, near) = PrevTokenEnd(recognizer);
                _errors.Add(new AntlrParseError
                {
                    Line = line,
                    Column = column,
                    Message = $"Expected {exp} after '{near}'"
                });
            }

            protected override void ReportInputMismatch(Antlr4.Runtime.Parser recognizer, InputMismatchException e)
            {
                // Legacy has two families of position semantics:
                //  - "Expected X" errors for a single expected token (')', ';', ...)
                //    report at the END of the previously consumed token;
                //  - "Unexpected token: X" (no valid expression/statement start)
                //    reports at the offending token itself.
                var expected = e.GetExpectedTokens().ToArray();
                if (expected.Length == 1)
                {
                    var exp = TokenDisplayName(expected[0], recognizer.Vocabulary);
                    // Legacy Expect()-style checks ('(' and identifier names) report
                    // at the offending token; others ("Expected ';'/')' after ...")
                    // report at the end of the previously consumed token.
                    if (expected[0] == UcmdParser.IDENTIFIER || expected[0] == UcmdParser.LPAREN)
                    {
                        _errors.Add(new AntlrParseError
                        {
                            Line = e.OffendingToken.Line,
                            Column = e.OffendingToken.Column + 1,
                            Message = $"Expected {exp}, got {GetTokenErrorDisplay(e.OffendingToken)}"
                        });
                        return;
                    }
                    var (line, column, near) = PrevTokenEnd(recognizer);
                    _errors.Add(new AntlrParseError
                    {
                        Line = line,
                        Column = column,
                        Message = $"Expected {exp} after '{near}', got {GetTokenErrorDisplay(e.OffendingToken)}"
                    });
                }
                else
                {
                    _errors.Add(new AntlrParseError
                    {
                        Line = e.OffendingToken.Line,
                        Column = e.OffendingToken.Column + 1,
                        Message = $"Unexpected token: {GetTokenErrorDisplay(e.OffendingToken)} (expected {ExpectedText(e.GetExpectedTokens(), recognizer.Vocabulary)})"
                    });
                }
            }

            protected override void ReportNoViableAlternative(Antlr4.Runtime.Parser recognizer, NoViableAltException e)
            {
                if (System.Environment.GetEnvironmentVariable("UCMD_HARNESS_DEBUG_NOVIABLE") == "1")
                {
                    var alts = new System.Text.StringBuilder();
                    if (e.DeadEndConfigs != null)
                    {
                        foreach (var ac in e.DeadEndConfigs.configs)
                        {
                            alts.Append(" " + ac);
                        }
                    }
                    System.Console.Error.WriteLine(
                        $"noViable: start={e.StartToken.TokenIndex}('{e.StartToken.Text}') " +
                        $"offending={e.OffendingToken.TokenIndex}('{e.OffendingToken.Text}') " +
                        $"current={recognizer.CurrentToken.TokenIndex}('{recognizer.CurrentToken.Text}')" + alts);
                }
                // The recognizer is still positioned at the decision start token;
                // report at the end of the token preceding the dead-end token,
                // matching the legacy "Expected ... after expression" positions.
                var offending = e.OffendingToken;
                var message = $"Unexpected token: {GetTokenErrorDisplay(offending)}";
                if (offending.TokenIndex > 0)
                {
                    var prev = recognizer.TokenStream.Get(offending.TokenIndex - 1);
                    _errors.Add(new AntlrParseError
                    {
                        Line = prev.Line,
                        Column = prev.Column + LegacyValueLength(prev) + 1,
                        Message = message
                    });
                }
                else
                {
                    _errors.Add(new AntlrParseError
                    {
                        Line = offending.Line,
                        Column = offending.Column + 1,
                        Message = message
                    });
                }
            }

            /// <summary>
            /// Extraneous-token positions follow the same legacy families as
            /// ReportInputMismatch: single IDENTIFIER/'(' expectations and
            /// "Unexpected token" style failures report at the offending token;
            /// single-token continuations ("Expected ';' after expression")
            /// report at the end of the previous token.
            /// </summary>
            protected override void ReportUnwantedToken(Antlr4.Runtime.Parser recognizer)
            {
                if (InErrorRecoveryMode(recognizer)) return;
                BeginErrorCondition(recognizer);

                var offending = recognizer.CurrentToken;
                var expected = GetExpectedTokens(recognizer).ToArray();
                var message = $"Unexpected token: {GetTokenErrorDisplay(offending)} (expected {ExpectedText(GetExpectedTokens(recognizer), recognizer.Vocabulary)})";

                bool atOffending = expected.Length != 1 ||
                                   expected[0] == UcmdParser.IDENTIFIER ||
                                   expected[0] == UcmdParser.LPAREN;
                if (atOffending || offending.TokenIndex == 0)
                {
                    _errors.Add(new AntlrParseError
                    {
                        Line = offending.Line,
                        Column = offending.Column + 1,
                        Message = message
                    });
                }
                else
                {
                    var prev = recognizer.TokenStream.Get(offending.TokenIndex - 1);
                    _errors.Add(new AntlrParseError
                    {
                        Line = prev.Line,
                        Column = prev.Column + LegacyValueLength(prev) + 1,
                        Message = message
                    });
                }
            }

            // ==================== error message formatting ====================

            /// <summary>
            /// Friendly rendering of an expected-token set: a single token or up to
            /// three are listed individually; larger sets collapse to a syntactic
            /// category ("an expression" / "a statement") so messages stay short
            /// enough for LLM consumers to act on.
            /// </summary>
            private static string ExpectedText(IntervalSet set, IVocabulary vocab)
            {
                var types = set.ToArray();
                if (types.Length == 1) return TokenDisplayName(types[0], vocab);

                if (types.Length <= 3)
                {
                    var parts = new string[types.Length];
                    for (int i = 0; i < types.Length; i++) parts[i] = TokenDisplayName(types[i], vocab);
                    return parts.Length == 2
                        ? parts[0] + " or " + parts[1]
                        : parts[0] + ", " + parts[1] + " or " + parts[2];
                }

                // Large sets: report the syntactic category by signature tokens.
                bool isExpression = set.Contains(UcmdParser.NEW) &&
                                    set.Contains(UcmdParser.NUMBER) &&
                                    set.Contains(UcmdParser.IDENTIFIER);
                if (isExpression) return "an expression";
                bool isStatement = set.Contains(UcmdParser.VAR) && set.Contains(UcmdParser.IF);
                if (isStatement) return "a statement";
                return "valid syntax";
            }

            /// <summary>Surface-syntax display name for a token type (keywords quoted).</summary>
            private static string TokenDisplayName(int tokenType, IVocabulary vocab)
            {
                switch (tokenType)
                {
                    case UcmdParser.IDENTIFIER: return "identifier";
                    case UcmdParser.NUMBER: return "number";
                    case UcmdParser.STRING: return "string";
                    case UcmdParser.BOOLEAN: return "'true' or 'false'";
                    case UcmdParser.INTERP_START: return "interpolated string";
                    case TokenConstants.EOF: return "end of file";
                    default:
                        // Keywords/punctuation have literal names like 'int' or ')'.
                        var literal = vocab.GetLiteralName(tokenType);
                        if (!string.IsNullOrEmpty(literal)) return literal;
                        var symbolic = vocab.GetSymbolicName(tokenType);
                        return symbolic ?? tokenType.ToString();
                }
            }

            /// <summary>Length of a legacy string token's unescaped content value.</summary>
            private static int LegacyStringContentLength(string tokenText)
            {
                var body = tokenText;
                if (body.StartsWith('"')) body = body.Substring(1);
                if (body.EndsWith('"')) body = body.Substring(0, body.Length - 1);
                int length = 0;
                for (int i = 0; i < body.Length; i++)
                {
                    if (body[i] == '\\' && i + 1 < body.Length) i++;
                    length++;
                }
                return length;
            }

            /// <summary>End position (1-based) of the token before the current one.</summary>
            private static (int line, int column, string near) PrevTokenEnd(Antlr4.Runtime.Parser recognizer)
            {
                var prev = recognizer.TokenStream.LT(-1);
                if (prev != null && prev.Type != TokenConstants.EOF)
                {
                    return (prev.Line, prev.Column + LegacyValueLength(prev) + 1, prev.Text ?? "");
                }
                var cur = recognizer.CurrentToken;
                return (cur.Line, cur.Column + 1, cur.Text ?? "");
            }

            /// <summary>
            /// Legacy lexer quirk: only identifiers, keywords, numbers and string
            /// literals carry a token Value; operator/punctuation tokens have an
            /// empty Value, so legacy "prev.Column + prev.Value.Length" positions
            /// land on the operator's start column rather than after it.
            /// </summary>
            private static int LegacyValueLength(IToken token)
            {
                switch (token.Type)
                {
                    case UcmdParser.STRING:
                        // Legacy string token Value excludes the quotes (and is
                        // unescaped); position math uses the content length.
                        return LegacyStringContentLength(token.Text);
                    case UcmdParser.IDENTIFIER:
                    case UcmdParser.NUMBER:
                    case UcmdParser.VAR:
                    case UcmdParser.INT:
                    case UcmdParser.FLOAT:
                    case UcmdParser.STRING_KW:
                    case UcmdParser.BOOL:
                    case UcmdParser.IF:
                    case UcmdParser.ELSE:
                    case UcmdParser.FOR:
                    case UcmdParser.FOREACH:
                    case UcmdParser.WHILE:
                    case UcmdParser.NEW:
                    case UcmdParser.IN:
                    case UcmdParser.AS:
                    case UcmdParser.BREAK:
                    case UcmdParser.CONTINUE:
                    case UcmdParser.RETURN:
                    case UcmdParser.VOID:
                    case UcmdParser.FUNCTION:
                    case UcmdParser.USING:
                    case UcmdParser.BOOLEAN:
                    case UcmdParser.NULL:
                        return token.Text?.Length ?? 0;
                    default:
                        return 0;
                }
            }
        }
    }
}
