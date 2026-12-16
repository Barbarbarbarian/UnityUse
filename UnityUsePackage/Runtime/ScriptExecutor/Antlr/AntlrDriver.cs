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
    internal sealed class AntlrParseError
    {
        public int Line;
        public int Column;
        public string Message = "";

        /// <summary>
        /// 未闭合字符串字面量的定向诊断（NU-99）：调用方据此追加定向 llm_hint。
        /// 报错文案本身只说"哪里没闭合"，"语句可以跨行"这类反误判信息走提示通道。
        /// </summary>
        public bool UnterminatedString;

        /// <summary>
        /// 多字符 char 字面量的定向诊断（NU-109）：'ab' 不匹配 CHAR 规则（char 只装得下一个
        /// 字符），词法碎片落到 UNKNOWN/普通 token 上，语法层只报裸 "Unexpected token"。
        /// 调用方据此追加定向 llm_hint（替代文案走提示通道，与 NU-99 同款分工）。
        /// </summary>
        public bool MultiCharLiteral;

        public override string ToString() => $"L{Line}:{Column} {Message}";
    }

    /// <summary>
    /// Drives the ANTLR lexer/parser for UCMD and builds the legacy AST via
    /// <see cref="AntlrAstBuilder"/>. Any lexer error, syntax error or builder
    /// error is collected; a non-empty error list means parse failure.
    /// </summary>
    internal static class AntlrDriver
    {
        public static (AstProgram? program, List<AntlrParseError> errors) Parse(string source)
        {
            var errors = new List<AntlrParseError>();
            try
            {
                var (tree, tokens) = RunAntlr(source, errors);

                // 未闭合字符串字面量（NU-99）先于一切语法诊断。词法器对缺闭合引号是容忍的
                //（STRING 规则的 '"'? 可选，legacy 行为），语法分析器看到的是合法 token，只能报
                // "后面的 token 不对"——而那往往是下一行的闭合引号或 EOF；行尾漏引号的形态甚至
                // 整段被静默接受。判定在 token 流上做（与词法器同一份输入，权威）
                var unterminated = FindUnterminatedString(tokens);
                if (unterminated != null)
                {
                    // 首个未闭合字符串之后引号配对全部翻转，其后的语法报错都是它的回声——
                    // 只报这一条，级联全丢
                    errors.Clear();
                    errors.Add(unterminated);
                    return (null, errors);
                }

                // 多字符 char 字面量（NU-109）：'ab' 不匹配 CHAR，碎片化的 token 让语法层
                // 只能报裸 "Unexpected token: '"'"。同款先于一切语法诊断：找到即定向单错
                var multiChar = FindMultiCharLiteral(tokens);
                if (multiChar != null)
                {
                    errors.Clear();
                    errors.Add(multiChar);
                    return (null, errors);
                }

                if (errors.Count > 0)
                {
                    // 严格分号模式（2026-10）：先做缺分号诊断——补 ';' 重解析干净则用
                    // 定向报错取代恢复级联；否则（其他语法错误）保留原始报错
                    var diagnosed = DiagnoseMissingSemicolons(source);
                    if (diagnosed != null) errors = diagnosed;
                    return (null, errors);
                }

                var builder = new AntlrAstBuilder(tokens, source, errors);
                var program = builder.BuildProgram(tree);
                // 降级备注(catch/throw 丢弃)随 Program 带出,消费方并入 llm_hints
                if (program != null && builder.CompilerNotes.Count > 0)
                {
                    foreach (var note in builder.CompilerNotes)
                        program.CompilerNotes.Add(note);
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

        /// <summary>跑一遍 lexer+parser（收集错误到 errors），返回树与 token 流。</summary>
        private static (UcmdParser.ProgramContext tree, CommonTokenStream tokens) RunAntlr(
            string source, List<AntlrParseError> errors)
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

            return (parser.program(), tokens);
        }

        // ==================== 未闭合字符串字面量（NU-99） ====================

        /// <summary>
        /// token 流上的未闭合字符串判定。三种形态：常规 STRING 扫到行尾/EOF 没遇到闭合引号；
        /// 逐字字符串 @"..." 未闭合时整条规则不匹配——'@' 落成 UNKNOWN、其后的引号成为未闭合
        /// STRING（按前一个 token 识别）；插值字符串 $"..." 的 INTERP_START 找不到配对的
        /// INTERP_END。返回首个问题的定向报错（位置=字面量起始），没有则 null。
        /// </summary>
        private static AntlrParseError? FindUnterminatedString(CommonTokenStream tokens)
        {
            try
            {
                // GetTokens 先 Fill：解析器因错提前收束时，这里把余下的输入词法完
                var all = tokens.GetTokens();
                IToken? interpStart = null;
                var interpDepth = 0;
                for (var i = 0; i < all.Count; i++)
                {
                    var t = all[i];
                    if (t.Type == UcmdLexer.STRING && !IsClosedString(t.Text!))
                    {
                        var verbatim = i > 0 && all[i - 1].Type == UcmdLexer.UNKNOWN && all[i - 1].Text == "@";
                        var at = verbatim ? all[i - 1] : t;
                        return new AntlrParseError
                        {
                            Line = at.Line,
                            Column = at.Column + 1,
                            UnterminatedString = true,
                            Message = verbatim
                                ? "Unterminated verbatim string literal: no closing '\"' found for the @\" starting here"
                                : "Unterminated string literal: the string starting at this quote has no closing '\"' " +
                                  "before the end of the line — a regular string cannot contain a line break"
                        };
                    }
                    if (t.Type == UcmdLexer.INTERP_START)
                    {
                        // 嵌套插值：只记最外层的起点——那是脚本作者要回去看的位置
                        if (interpDepth == 0) interpStart = t;
                        interpDepth++;
                    }
                    else if (t.Type == UcmdLexer.INTERP_END && interpDepth > 0)
                    {
                        interpDepth--;
                        if (interpDepth == 0) interpStart = null;
                    }
                }
                if (interpStart != null)
                    return new AntlrParseError
                    {
                        Line = interpStart.Line,
                        Column = interpStart.Column + 1,
                        UnterminatedString = true,
                        Message = "Unterminated interpolated string literal: no closing '\"' found for the $\" starting here"
                    };
            }
            catch (Exception)
            {
                // 词法中途抛出（如 '}' 导致 mode 栈下溢）：交给既有的异常/语法错误路径
            }
            return null;
        }

        /// <summary>STRING token 文本是否带着闭合引号结束（转义对里的 '\"' 不算闭合）。</summary>
        private static bool IsClosedString(string text)
        {
            for (var i = 1; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '\\') i++;
                else if (c == '"') return true;
            }
            return false;
        }

        // ==================== 多字符 char 字面量（NU-109） ====================

        /// <summary>
        /// token 流上的多字符 char 判定：'ab' 不匹配 CHAR（char 只装一个字符），开引号落成
        /// UNKNOWN '\''，中间内容按普通 token 词法，闭引号又是一个 UNKNOWN '\''。形态 =
        /// 同一行的 UNKNOWN '\'' …（内容 token 总字符数 ≥ 2）… UNKNOWN '\''。返回定向报错
        ///（位置=开引号），没有则 null。空 '' 与单字符合法 CHAR 都不在此列。
        /// </summary>
        private static AntlrParseError? FindMultiCharLiteral(CommonTokenStream tokens)
        {
            try
            {
                var all = tokens.GetTokens();
                for (var i = 0; i < all.Count; i++)
                {
                    if (all[i].Type != UcmdLexer.UNKNOWN || all[i].Text != "'") continue;
                    var open = all[i];

                    // 同行向后找闭引号；内容字符数按 token 文本累计（跳过隐藏通道的空白）
                    var content = 0;
                    var contentSb = new System.Text.StringBuilder();
                    for (var j = i + 1; j < all.Count; j++)
                    {
                        var t = all[j];
                        if (t.Channel != TokenConstants.DefaultChannel) continue;
                        if (t.Line != open.Line) break; // 引号配对不跨行——那是别的错误
                        if (t.Type == UcmdLexer.UNKNOWN && t.Text == "'")
                        {
                            if (content >= 2)
                            {
                                return new AntlrParseError
                                {
                                    Line = open.Line,
                                    Column = open.Column + 1,
                                    MultiCharLiteral = true,
                                    Message = $"Character literal '{contentSb}' has {content} characters — a char holds " +
                                              "exactly one; use a string literal \"" + contentSb + "\" instead"
                                };
                            }
                            break; // ''（空）或 1 字符：交回既有错误路径
                        }
                        content += t.Text!.Length;
                        if (contentSb.Length < 12) contentSb.Append(t.Text); // 文案里的字面量截断到可读长度
                    }
                }
            }
            catch (Exception)
            {
                // 词法中途抛出（mode 栈等）：交给既有的异常/语法错误路径
            }
            return null;
        }

        // ==================== 严格分号诊断（2026-10） ====================

        /// <summary>
        /// 严格分号模式的缺分号诊断：主解析失败后，按换行启发式在每个疑似语句行尾补一个
        /// ';' 重新解析。补后 100% 干净 ⇒ 失败的唯一根因是缺分号，按补入位置生成定向
        /// "Expected ';'" 报错（取代 ANTLR 恢复级联）；否则保留原始错误——其他语法错误
        /// 完全不受影响。启发式失败安全：任何误补都会让重解析失败，自动退回原始报错。
        /// </summary>
        private static List<AntlrParseError>? DiagnoseMissingSemicolons(string source)
        {
            var fixedSource = InsertSemicolonGuesses(source, out var insertionPoints);
            if (insertionPoints.Count == 0) return null;

            var retryErrors = new List<AntlrParseError>();
            RunAntlr(fixedSource, retryErrors);
            if (retryErrors.Count > 0) return null;

            var result = new List<AntlrParseError>();
            foreach (var (errLine, errCol, codeLine) in insertionPoints)
            {
                result.Add(new AntlrParseError
                {
                    Line = errLine,
                    Column = errCol,
                    Message = $"Expected ';' (UCMD requires semicolons after statements — statement ends at line {codeLine})"
                });
            }
            return result;
        }

        /// <summary>行尾为这些字符时是续行（运算符/点/逗号/开括号等），不补 ';'。</summary>
        private static readonly HashSet<char> LineEndNoInsert = new HashSet<char>
            { ';', '{', '}', ',', '.', '(', '[', ':', '?', '&', '|', '+', '-', '*', '/', '%', '=', '<', '>', '~', '^' };

        /// <summary>下一行以这些字符开头时是续行（调用实参/索引/二元运算/成员访问等），不补。</summary>
        private static readonly HashSet<char> NextStartNoInsert = new HashSet<char>
            { ')', ']', ',', '.', '?', '&', '|', '+', '-', '*', '/', '%', '<', '>', '=', ':', '~', '^', '(' };

        /// <summary>下一行以这些关键字开头时是语法续接，不补。</summary>
        private static readonly HashSet<string> NextWordNoInsert = new HashSet<string> { "else", "in", "as", "is" };

        /// <summary>行内容仅为这些关键字时不补（块结构关键字，等 body/块跟在后面）。</summary>
        private static readonly HashSet<string> CurWordNoInsert = new HashSet<string> { "else", "do", "try", "catch", "finally" };

        /// <summary>控制头关键字：行尾 ')' 时单语句体可能跟在下一行，不补。</summary>
        private static readonly HashSet<string> ControlHeaders = new HashSet<string> { "if", "else", "for", "foreach", "while" };

        /// <summary>
        /// 按换行启发式在疑似语句行尾插入 ';'。返回补后的源码（\r\n 归一为 \n——解析等价），
        /// 并给出每个插入点的报错位置（下一代码 token 的 1-based line/column；EOF 时为行尾）。
        /// </summary>
        private static string InsertSemicolonGuesses(
            string source, out List<(int errLine, int errCol, int codeLine)> insertionPoints)
        {
            insertionPoints = new List<(int, int, int)>();

            var normalized = source.Replace("\r\n", "\n");
            var lines = normalized.Split('\n');

            // 每个含代码的行：行号、原始行、代码末尾（行注释/块注释之前）的原始列、首词
            var codeLines = new List<(int lineNo, string raw, int codeEnd, string firstWord, char firstChar, int firstCol)>();
            bool inBlock = false;
            for (int i = 0; i < lines.Length; i++)
            {
                var (blockAfter, codeEnd) = ScanLineCodeEnd(lines[i], inBlock);
                inBlock = blockAfter;
                var code = lines[i].Substring(0, codeEnd);
                var trimmedStart = code.TrimStart();
                if (trimmedStart.Length == 0) continue;   // 空行/纯注释行：不构成语句边界
                int firstCol = code.Length - trimmedStart.Length;
                codeLines.Add((i + 1, lines[i], codeEnd, ExtractWord(trimmedStart), trimmedStart[0], firstCol));
            }

            var sb = new System.Text.StringBuilder(normalized);
            // 行起始绝对偏移；自后向前插入避免位移
            int[] lineStarts = new int[lines.Length + 1];
            for (int i = 0; i < lines.Length; i++) lineStarts[i + 1] = lineStarts[i] + lines[i].Length + 1;

            for (int k = codeLines.Count - 1; k >= 0; k--)
            {
                var cur = codeLines[k];
                var code = cur.raw.Substring(0, cur.codeEnd);
                var trimmedEnd = code.TrimEnd();
                if (trimmedEnd.Length == 0) continue;
                char last = trimmedEnd[trimmedEnd.Length - 1];

                if (LineEndNoInsert.Contains(last)) continue;
                if (ControlHeaders.Contains(cur.firstWord) && last == ')') continue;      // 控制头，单语句体可跟行
                if (CurWordNoInsert.Contains(cur.firstWord) && trimmedEnd == cur.firstWord) continue;

                bool hasNext = k + 1 < codeLines.Count;
                if (hasNext)
                {
                    var next = codeLines[k + 1];
                    if (NextStartNoInsert.Contains(next.firstChar)) continue;
                    if (NextWordNoInsert.Contains(next.firstWord)) continue;
                }

                sb.Insert(lineStarts[cur.lineNo - 1] + cur.codeEnd, ';');
                int errLine, errCol;
                if (hasNext) { var next = codeLines[k + 1]; errLine = next.lineNo; errCol = next.firstCol + 1; }
                else { errLine = cur.lineNo; errCol = trimmedEnd.Length + 1; }
                insertionPoints.Add((errLine, errCol, cur.lineNo));
            }

            insertionPoints.Reverse();   // 倒序插入防位移，报错顺序恢复自上而下
            return sb.ToString();
        }

        /// <summary>
        /// 扫描一行，返回代码真正结束的原始列（'//' 注释之前；块注释内容不算代码）与
        /// 块注释是否跨行未闭合。字符串/字符字面量状态在行内跟踪（UCMD 字面量不含裸换行）。
        /// </summary>
        private static (bool blockAfter, int codeEnd) ScanLineCodeEnd(string line, bool inBlock)
        {
            bool inStr = false, inChar = false;
            int i = 0;
            while (i < line.Length)
            {
                char c = line[i];
                if (inBlock)
                {
                    if (c == '*' && i + 1 < line.Length && line[i + 1] == '/') { inBlock = false; i += 2; }
                    else i++;
                    continue;
                }
                if (inStr || inChar)
                {
                    if (c == '\\') i += 2;
                    else
                    {
                        if (inStr && c == '"') inStr = false;
                        else if (inChar && c == '\'') inChar = false;
                        i++;
                    }
                    continue;
                }
                if (c == '"') { inStr = true; i++; continue; }
                if (c == '\'') { inChar = true; i++; continue; }
                if (c == '/' && i + 1 < line.Length && line[i + 1] == '/') return (false, i);
                if (c == '/' && i + 1 < line.Length && line[i + 1] == '*') { inBlock = true; i += 2; continue; }
                i++;
            }
            return (inBlock, line.Length);
        }

        /// <summary>行首词（字母/下划线序列），用于关键字判断。</summary>
        private static string ExtractWord(string s)
        {
            int n = 0;
            while (n < s.Length && (char.IsLetter(s[n]) || s[n] == '_')) n++;
            return s.Substring(0, n);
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
                    case UcmdParser.STRING:
                    case UcmdParser.VERBATIM_STRING: return "string";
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
                    case UcmdParser.VERBATIM_STRING:
                        // verbatim 内容长度：去 @ 与首尾引号后折叠 "" 成 "
                        var vb = token.Text.Length >= 3 ? token.Text.Substring(2, token.Text.Length - 3) : "";
                        return vb.Replace("\"\"", "\"").Length;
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
