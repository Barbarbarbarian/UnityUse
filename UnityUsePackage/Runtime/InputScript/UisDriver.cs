#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Antlr4.Runtime;
using Antlr4.Runtime.Misc;
using Antlr4.Runtime.Tree;
using UnityUse.InputScript.Antlr.Gen;

namespace UnityUse.InputScript
{
    /// <summary>
    /// UIS 解析驱动：源码 → 时间线。语法管形态（ANTLR），动词语义在此校验。
    /// 错误策略：**一次性全报**（语法 + 语义混编、按行排序），每条带修复建议——
    /// 对迭代中的 agent，报错文本是阅读频率最高的文档（UISInputScript.md §10.3）。
    /// </summary>
    public static class UisDriver
    {
        /// <summary>支持的动词表（驱动层语义校验 + 未知动词建议来源）。两族并存：
        /// 输入动词（物理忠实契约）+ 动作动词（世界/编辑器操作，2026-10 批次）。</summary>
        public static readonly string[] KnownVerbs =
        {
            "move", "click", "key", "tap", "type", "drag", "hold", "scroll",
            "wait", "wait-until-active", "wait-until-log", "wait-until-true", "repeat",
            "log", "pause_editor", "stop_play", "screenshot", "profiler_record", "profiler_stop"
        };

        /// <summary>动作动词（无射线/目标语义，`!` 修饰符无意义——校验层拒绝）。</summary>
        private static readonly HashSet<string> ActionVerbs = new()
        { "log", "pause_editor", "stop_play", "screenshot", "profiler_record", "profiler_stop" };

        /// <summary>需要注入后端（P2）才能执行的动词——P1 dispatch 后端下提交期即报能力错误。</summary>
        public static readonly string[] InjectedOnlyVerbs = { "key", "tap", "hold", "type" };

        public static (UisTimeline? timeline, List<UisParseError> errors) Parse(string source)
        {
            var errors = new List<UisParseError>();
            if (string.IsNullOrWhiteSpace(source))
            {
                errors.Add(new UisParseError { Line = 1, Column = 0, Message = "Script is empty." });
                return (null, errors);
            }

            // BOM 容错（与 UCMD 驱动同款卫生）
            source = source.TrimStart('\uFEFF');

            var stream = new AntlrInputStream(source);
            var lexer = new UisLexer(stream);
            var tokens = new CommonTokenStream(lexer);
            var parser = new UisParser(tokens);

            var syntaxErrors = new List<UisParseError>();
            lexer.RemoveErrorListeners();
            parser.RemoveErrorListeners();
            lexer.AddErrorListener(new CollectingListener(syntaxErrors, isLexer: true));
            parser.AddErrorListener(new CollectingListener(syntaxErrors, isLexer: false));

            var program = parser.script().program();

            if (syntaxErrors.Count > 0)
            {
                // 语法错误存在时不再做语义校验（AST 可能残缺），全量返回语法错误
                syntaxErrors.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Column.CompareTo(b.Column));
                return (null, syntaxErrors);
            }

            var timeline = new UisTimeline();
            foreach (var item in program.item())
            {
                if (item.statement() != null)
                    timeline.Statements.Add(BuildStatement(item.statement(), timeline));
            }
            timeline.TotalLines = CountLines(source);

            // 语义校验（全部收集）
            foreach (var stmt in timeline.Statements)
                ValidateStatement(stmt, errors);

            if (errors.Count > 0)
            {
                errors.Sort((a, b) => a.Line.CompareTo(b.Line));
                return (null, errors);
            }
            return (timeline, errors);
        }

        // ── 语义校验：动词已知性 + 每动词参数形状 ──

        private static void ValidateStatement(UisStmt stmt, List<UisParseError> errors)
        {
            switch (stmt)
            {
                case UisRepeatStmt rep:
                    if (rep.Count <= 0)
                        errors.Add(err(rep.Line, $"repeat count must be >= 1, got {rep.Count}"));
                    foreach (var inner in rep.Body)
                        ValidateStatement(inner, errors);
                    break;

                case UisActionStmt act:
                    ValidateAction(act, errors);
                    break;
            }
        }

        private static void ValidateAction(UisActionStmt act, List<UisParseError> errors)
        {
            var verb = act.Verb;

            if (!KnownVerbs.Contains(verb))
            {
                var suggestion = SuggestVerb(verb);
                errors.Add(err(act.Line,
                    $"unknown verb '{verb}'",
                    suggestion != null ? $"did you mean '{suggestion}'? Known verbs: {string.Join(", ", KnownVerbs)}" : null));
                return;
            }

            switch (verb)
            {
                case "move":
                    RequireTarget(act, errors);
                    if (CountTargets(act) > 1)
                        errors.Add(err(act.Line, "move: at most one target"));
                    break;

                case "click":
                    // [button] target —— button 是首个 IDENT（left/right/middle）且后面还有目标
                    var first = act.Args.FirstOrDefault();
                    if (first is UisIdentArg id && IsButtonName(id.Name) && act.Args.Count >= 2 && IsTargetOrQuoted(act.Args[1]))
                    {
                        if (act.Args.Count > 2)
                            errors.Add(err(act.Line, $"click: unexpected argument after target (got {DescribeArg(act.Args[2])})",
                                "form: click [left|right|middle] <target>"));
                    }
                    else
                    {
                        RequireTarget(act, errors);
                    }
                    break;

                case "key":
                    if (act.Args.Count != 2 || act.Args[0] is not UisIdentArg mode || act.Args[1] is not UisIdentArg key)
                        errors.Add(err(act.Line, "key: form is 'key down|up <KeyName>'",
                            "e.g. key down LeftControl / key up W (key names = Unity KeyCode enum)"));
                    else if (mode.Name != "down" && mode.Name != "up")
                        errors.Add(err(act.Line, $"key: first argument must be 'down' or 'up', got '{mode.Name}'"));
                    break;

                case "tap":
                    if (act.Args.Count != 1 || act.Args[0] is not UisIdentArg)
                        errors.Add(err(act.Line, "tap: form is 'tap <KeyName>'", "e.g. tap Space"));
                    break;

                case "type":
                    // 位置消歧（引号路径引入后）：两个 STRING → 第一个是引号目标、第二个是文本；
                    // 单个 STRING → 文本（目标缺省=当前焦点）
                    var strs = act.Args.Where(a => a is UisStringArg).ToList();
                    if (strs.Count is not (1 or 2))
                        errors.Add(err(act.Line, "type: requires one quoted text (plus optional quoted-path target)",
                            "form: type [\"target path\"] \"text\""));
                    var targets = act.Args.Count(IsTargetish) + Math.Max(0, strs.Count - 1);
                    if (targets > 1)
                        errors.Add(err(act.Line, "type: at most one target"));
                    if (strs.Count >= 1 && targets + 1 != act.Args.Count)
                        errors.Add(err(act.Line, "type: unexpected extra arguments", "form: type [\"target path\"] \"text\""));
                    break;

                case "drag":
                    // target -> target [over duration]
                    var arrowIdx = act.Args.FindIndex(a => a is UisArrowArg);
                    if (arrowIdx != 1 || act.Args.Count < 3 || !IsTargetOrQuoted(act.Args[0]) || !IsTargetOrQuoted(act.Args[2]))
                        errors.Add(err(act.Line, "drag: form is 'drag <from> -> <to> [over Nf]'", "e.g. drag @Canvas/Bag/SlotA -> @Canvas/Bag/SlotB over 12f"));
                    if (act.Args.Count == 5)
                    {
                        if (act.Args[3] is not UisIdentArg over || over.Name != "over")
                            errors.Add(err(act.Line, "drag: 4th argument must be 'over'"));
                        if (act.Args[4] is not UisNumberArg d || d.Unit == null)
                            errors.Add(err(act.Line, "drag: 'over' requires a duration with unit (e.g. over 12f)"));
                    }
                    else if (act.Args.Count is not (3 or 5))
                        errors.Add(err(act.Line, "drag: unexpected argument count", "form: drag <from> -> <to> [over Nf]"));
                    break;

                case "hold":
                    if (act.Args.Count != 2 || act.Args[0] is not UisIdentArg)
                        errors.Add(err(act.Line, "hold: form is 'hold <KeyName> <duration>'", "e.g. hold W 30f"));
                    else if (act.Args[1] is not UisNumberArg dur || dur.Unit == null)
                        errors.Add(err(act.Line, "hold: requires a duration with unit", "e.g. hold W 30f (f = frames, ms, s)"));
                    break;

                case "scroll":
                {
                    // scroll [target] ±N —— 目标可选（缺省=当前指针处），N 为滚轮刻度（带符号）
                    var notches = act.Args.FindAll(a => a is UisNumberArg);
                    var scrollTargets = act.Args.FindAll(IsTargetOrQuoted);
                    var valid = notches.Count == 1
                                && ((UisNumberArg)notches[0]).Unit == null
                                && Math.Abs(((UisNumberArg)notches[0]).Value) >= 1
                                && scrollTargets.Count <= 1
                                && act.Args.Count == notches.Count + scrollTargets.Count;
                    if (!valid)
                        errors.Add(err(act.Line, "scroll: form is 'scroll [<target>] ±N' (N = notches; dispatch moves 10% of scroll range per notch)",
                            "e.g. scroll @Canvas/ListView +3 / scroll -2"));
                    break;
                }

                case "wait":
                    if (act.Args.Count != 1 || act.Args[0] is not UisNumberArg w || w.Unit == null)
                        errors.Add(err(act.Line, "wait: form is 'wait <duration>' with a unit", "e.g. wait 30f / wait 500ms / wait 2s"));
                    break;

                case "wait-until-active":
                    ValidateWaitUntil(act, errors, requirePath: true);
                    break;

                case "wait-until-log":
                    ValidateWaitUntil(act, errors, requirePath: false);
                    break;

                case "wait-until-true":
                    // wait-until-true "UCMD bool 表达式" [timeout N] —— 表达式必须引号(含 > < ( ) 等
                    // UIS 词法没有的 token),裸词拒绝;严格 bool(§3.8);'!' 无意义拒绝
                    var core = new List<UisArg>();
                    for (var i = 0; i < act.Args.Count; i++)
                    {
                        if (act.Args[i] is UisIdentArg idt && idt.Name == "timeout")
                        {
                            if (i + 1 >= act.Args.Count || act.Args[i + 1] is not UisNumberArg d || d.Unit == null)
                                errors.Add(err(act.Line, "timeout requires a duration with unit", "e.g. timeout 5s"));
                            else
                                i++;   // 消费时长参数
                        }
                        else
                        {
                            core.Add(act.Args[i]);
                        }
                    }
                    var exprArg = core.FirstOrDefault(a => a is UisStringArg);
                    if (core.Count != 1 || exprArg == null)
                        errors.Add(err(act.Line, "wait-until-true: requires exactly one quoted UCMD bool expression",
                            "e.g. wait-until-true \"Time.frameCount >= 100\" timeout 5s — bare words are rejected (expressions contain > < ( ) which UIS lexing does not have)"));
                    else if (((UisStringArg)exprArg).Value.Trim().Length == 0)
                        errors.Add(err(act.Line, "wait-until-true: expression is empty"));
                    if (act.Severity == UisSeverity.Strict)
                        errors.Add(err(act.Line,
                            "wait-until-true: '!' is meaningless for waits (no raycast/target semantics)",
                            "remove the '!' — or use '?' to tolerate a timeout"));
                    break;

                // ── 动作动词（2026-10 批次）──

                case "log":
                    // log "message" [info|warning|error] —— STRING 消息必带，级别可选
                    if (act.Args.Count is < 1 or > 2 || act.Args[0] is not UisStringArg)
                        errors.Add(err(act.Line, "log: form is 'log \"message\" [info|warning|error]'",
                            "message is a quoted string (it lands in get_logs with a [USL] prefix)"));
                    else if (act.Args.Count == 2 &&
                             (act.Args[1] is not UisIdentArg lvl || lvl.Name is not ("info" or "warning" or "error")))
                        errors.Add(err(act.Line, "log: level must be one of info|warning|error"));
                    break;

                case "pause_editor":
                    // pause_editor [true|false] —— 目标值可选，默认 true
                    if (act.Args.Count > 1 || (act.Args.Count == 1 &&
                             (act.Args[0] is not UisIdentArg v || v.Name is not ("true" or "false"))))
                        errors.Add(err(act.Line, "pause_editor: form is 'pause_editor [true|false]'",
                            "freezes the editor (player loop) at this timeline point; false resumes"));
                    break;

                case "stop_play":
                case "profiler_stop":
                    if (act.Args.Count != 0)
                        errors.Add(err(act.Line, $"{verb}: takes no arguments"));
                    break;

                case "screenshot":
                    // screenshot ["path.png"] —— 路径可选（默认 Temp/ 时间戳名），必须引号（IDENT 不含 '.'）
                    if (act.Args.Count > 1 || (act.Args.Count == 1 && act.Args[0] is not UisStringArg))
                        errors.Add(err(act.Line, "screenshot: form is 'screenshot [\"path.png\"]'",
                            "game view by default; path must be quoted (dots/spaces are not valid bare words); written at end of frame — follow with 'wait 10f' before reading"));
                    break;

                case "profiler_record":
                    // profiler_record ["session.data"] —— 会话文件可选（相对工程根；缺省内存缓冲模式）
                    if (act.Args.Count > 1 || (act.Args.Count == 1 && act.Args[0] is not UisStringArg))
                        errors.Add(err(act.Line, "profiler_record: form is 'profiler_record [\"file.data\"]'",
                            "with a path, records to a Profiler session file; without, in-memory buffer (pair with profiler_stop)"));
                    break;
            }

            // 动作动词无射线/目标语义：'!' 修饰符无意义，校验层拒绝（语法层不感知动词身份）
            if (ActionVerbs.Contains(verb) && act.Severity == UisSeverity.Strict)
                errors.Add(err(act.Line,
                    $"{verb}: '!' is meaningless for action verbs (no raycast/target semantics)",
                    "remove the '!' — or use '?' to tolerate editor-only unavailability"));

            // 单位合法性（所有数值参数统一检查）
            foreach (var n in act.Args.OfType<UisNumberArg>())
            {
                if (n.Unit != null && n.Unit is not ("f" or "ms" or "s"))
                    errors.Add(err(n.Line, $"unknown time unit '{n.Unit}'", "use f (frames), ms (milliseconds) or s (seconds)"));
            }
        }

        private static void ValidateWaitUntil(UisActionStmt act, List<UisParseError> errors, bool requirePath)
        {
            // 形态：[target|filter] [timeout duration]
            var coreArgs = new List<UisArg>();
            for (var i = 0; i < act.Args.Count; i++)
            {
                if (act.Args[i] is UisIdentArg id && id.Name == "timeout")
                {
                    if (i + 1 >= act.Args.Count || act.Args[i + 1] is not UisNumberArg d || d.Unit == null)
                        errors.Add(err(act.Line, "timeout requires a duration with unit", "e.g. timeout 5s"));
                    else
                        i++; // 消费掉时长参数
                }
                else
                {
                    coreArgs.Add(act.Args[i]);
                }
            }

            if (coreArgs.Count == 0)
                errors.Add(err(act.Line, $"{act.Verb}: requires " + (requirePath ? "a target path" : "a filter (quoted string or single word)"),
                    requirePath ? "e.g. wait-until-active Canvas/ResultPanel timeout 5s" : "e.g. wait-until-log \"saved\" timeout 3s"));
            else if (coreArgs.Count > 1)
                errors.Add(err(act.Line, $"{act.Verb}: too many arguments"));
        }

        private static void RequireTarget(UisActionStmt act, List<UisParseError> errors)
        {
            if (!act.Args.Any(IsTargetOrQuoted))
                errors.Add(err(act.Line, $"{act.Verb}: requires a target",
                    "target = path (Canvas/Panel/Btn), @path, @path ±dx,±dy, or x,y screen pixels (bottom-left origin)"));
        }

        // 目标判定：路径/坐标 + IDENT（单段路径在语法层就是 IDENT，按动词语境解释）
        private static bool IsTargetish(UisArg a) => a is UisPathArg or UisCoordArg or UisIdentArg;

        // 引号路径扩展：目标位动词的 STRING 参数按路径解释（wait-until-log 的过滤词除外，
        // type 按位置消歧）
        private static bool IsTargetOrQuoted(UisArg a) => a is UisPathArg or UisCoordArg or UisIdentArg or UisStringArg;

        private static int CountTargets(UisActionStmt act) => act.Args.Count(IsTargetOrQuoted);

        private static bool IsButtonName(string s) => s is "left" or "right" or "middle";

        private static string DescribeArg(UisArg a) => a switch
        {
            UisStringArg => "string",
            UisNumberArg n => n.Unit != null ? $"duration {n.Value}{n.Unit}" : $"number {n.Value}",
            UisCoordArg => "coordinate",
            UisPathArg p => $"path '{p.Path}'",
            UisIdentArg i => $"'{i.Name}'",
            UisArrowArg => "'->'",
            _ => "?"
        };

        // ── 未知动词建议：编辑距离 ≤ 2 或前缀 ──

        private static string? SuggestVerb(string verb)
        {
            foreach (var known in KnownVerbs)
                if (known.StartsWith(verb, StringComparison.Ordinal) || EditDistance(verb, known) <= 2)
                    return known;
            return null;
        }

        private static int EditDistance(string a, string b)
        {
            var dp = new int[a.Length + 1, b.Length + 1];
            for (var i = 0; i <= a.Length; i++) dp[i, 0] = i;
            for (var j = 0; j <= b.Length; j++) dp[0, j] = j;
            for (var i = 1; i <= a.Length; i++)
                for (var j = 1; j <= b.Length; j++)
                    dp[i, j] = Math.Min(Math.Min(dp[i - 1, j] + 1, dp[i, j - 1] + 1),
                        dp[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return dp[a.Length, b.Length];
        }

        // ── 解析树 → AST ──

        private static UisStmt BuildStatement(UisParser.StatementContext ctx, UisTimeline timeline)
        {
            if (ctx.repeatStmt() != null)
            {
                var r = ctx.repeatStmt();
                var stmt = new UisRepeatStmt
                {
                    Line = LineOf(ctx),
                    Verb = "repeat",
                    Severity = SeverityOf(r.modifier()),
                    Count = int.Parse(r.count.Text)
                };
                if (r.block() != null)
                {
                    foreach (var item in r.block().program().item())
                        if (item.statement() != null)
                            stmt.Body.Add(BuildStatement(item.statement(), timeline));
                }
                else if (r.actionStmt() != null)
                {
                    stmt.Body.Add(BuildAction(r.actionStmt()));
                }
                return stmt;
            }

            return BuildAction(ctx.actionStmt());
        }

        private static UisActionStmt BuildAction(UisParser.ActionStmtContext ctx)
        {
            var act = new UisActionStmt
            {
                Line = LineOf(ctx),
                Verb = ctx.verb.Text,
                Severity = SeverityOf(ctx.modifier())
            };
            foreach (var arg in ctx.arg())
                act.Args.Add(BuildArg(arg));
            return act;
        }

        private static UisArg BuildArg(UisParser.ArgContext ctx)
        {
            var line = LineOf(ctx);
            switch (ctx)
            {
                case UisParser.StringArgContext s:
                    return new UisStringArg { Line = line, Value = Unquote(s.STRING().GetText()) };
                case UisParser.DurationArgContext d:
                    return BuildNumber(d.duration().number(), d.duration().unit, line);
                case UisParser.CoordArgContext c:
                    return BuildCoord(c.coordinate().a, c.coordinate().sx, c.coordinate().b, c.coordinate().sy, line);
                case UisParser.PathArgContext pe:
                    var offsetCtx = pe.pathExpr().offset();
                    return new UisPathArg
                    {
                        Line = line,
                        Path = pe.pathExpr().p.GetText(),
                        AtSign = true,
                        Offset = offsetCtx != null
                            ? BuildCoord(offsetCtx.a, offsetCtx.sx, offsetCtx.b, offsetCtx.sy, line)
                            : null
                    };
                case UisParser.BarePathArgContext bp:
                    return new UisPathArg { Line = line, Path = bp.path().GetText(), AtSign = false, Offset = null };
                case UisParser.SignedNumArgContext sn:
                    var snVal = double.Parse(sn.n.GetText(), System.Globalization.CultureInfo.InvariantCulture);
                    return new UisNumberArg
                    {
                        Line = line,
                        Value = sn.s.GetText() == "-" ? -snVal : snVal,
                        Unit = null   // scroll ±N：刻度数（带符号已折入 Value）
                    };
                case UisParser.IdentArgContext id:
                    return new UisIdentArg { Line = line, Name = id.IDENT().GetText() };
                case UisParser.ArrowArgContext:
                    return new UisArrowArg { Line = line };
                default:
                    return new UisIdentArg { Line = line, Name = ctx.GetText() };
            }
        }

        private static UisNumberArg BuildNumber(UisParser.NumberContext num, IToken? unit, int line)
        {
            return new UisNumberArg
            {
                Line = line,
                Value = double.Parse(num.GetText(), System.Globalization.CultureInfo.InvariantCulture),
                Unit = unit != null ? unit.Text : null
            };
        }

        private static UisCoordArg BuildCoord(UisParser.NumberContext a, UisParser.SignContext? sx,
            UisParser.NumberContext b, UisParser.SignContext? sy, int line)
        {
            var ax = double.Parse(a.GetText(), System.Globalization.CultureInfo.InvariantCulture);
            var ay = double.Parse(b.GetText(), System.Globalization.CultureInfo.InvariantCulture);
            return new UisCoordArg
            {
                Line = line,
                X = sx != null && sx.GetText() == "-" ? -ax : ax,
                Y = sy != null && sy.GetText() == "-" ? -ay : ay
            };
        }

        private static UisSeverity SeverityOf(UisParser.ModifierContext? mod) => mod == null
            ? UisSeverity.None
            : mod.GetText() == "?" ? UisSeverity.Tolerant : UisSeverity.Strict;

        private static int LineOf(ParserRuleContext ctx) => ctx.Start.Line;

        private static string Unquote(string raw)
        {
            var inner = raw.Substring(1, raw.Length - 2);
            return inner.Replace("\\\"", "\"").Replace("\\\\", "\\");
        }

        private static int CountLines(string source)
        {
            var count = 0;
            foreach (var line in source.Split('\n'))
            {
                var trimmed = line.Trim().TrimStart('\r');
                if (trimmed.Length > 0 && !trimmed.StartsWith("//"))
                    count++;
            }
            return count;
        }

        private static UisParseError err(int line, string message, string? hint = null) =>
            new() { Line = line, Column = 0, Message = message, Hint = hint };

        /// <summary>收集型错误监听器（语法错误一次性全报）。</summary>
        private sealed class CollectingListener : IAntlrErrorListener<IToken>, IAntlrErrorListener<int>
        {
            private readonly List<UisParseError> _sink;
            private readonly bool _isLexer;

            public CollectingListener(List<UisParseError> sink, bool isLexer)
            {
                _sink = sink;
                _isLexer = isLexer;
            }

            void IAntlrErrorListener<IToken>.SyntaxError(TextWriter output, IRecognizer recognizer, IToken offendingSymbol,
                int line, int charPositionInLine, string msg, RecognitionException e)
                => Add(line, charPositionInLine, msg, TokenText(offendingSymbol));

            void IAntlrErrorListener<int>.SyntaxError(TextWriter output, IRecognizer recognizer, int offendingSymbol,
                int line, int charPositionInLine, string msg, RecognitionException e)
                => Add(line, charPositionInLine, msg, _isLexer ? $"'{(char)offendingSymbol}'" : null);

            private void Add(int line, int col, string msg, string? tokenText)
            {
                var hint = tokenText switch
                {
                    "'" => "unclosed string literal",
                    "{" or "}" => "blocks use { } braces; statements inside are newline-separated",
                    _ => null
                };
                _sink.Add(new UisParseError { Line = line, Column = col, Message = msg, Hint = hint });
            }

            private static string? TokenText(IToken? t) => t?.Text;
        }
    }
}
