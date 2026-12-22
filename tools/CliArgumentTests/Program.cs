using UnityUse.Cli.Commands;

var failures = 0;
var checks = 0;

void Check(bool condition, string name)
{
    checks++;
    if (!condition)
    {
        failures++;
        Console.WriteLine($"FAIL: {name}");
    }
}

Dictionary<string, string>? Parse(
    string[] args,
    out List<string> positionals,
    HashSet<string>? optionalNumericFlags = null)
{
    var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "--grid", "--view", "--output", "--real",
    };
    return ParserProbe.Parse(
        args,
        known,
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "--real" },
        out positionals,
        optionalNumericFlags);
}

var optionalGrid = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "--grid" };

var flags = Parse(["--grid"], out var positionals, optionalGrid);
Check(flags != null && flags["--grid"] == "", "bare --grid uses the optional-value marker");
Check(positionals.Count == 0, "bare --grid leaves no positional");

flags = Parse(["--grid=100"], out positionals, optionalGrid);
Check(flags != null && flags["--grid"] == "100", "--grid=100 parses its numeric value");

flags = Parse(["--grid", "100"], out positionals, optionalGrid);
Check(flags != null && flags["--grid"] == "100", "--grid 100 consumes its numeric value");

flags = Parse(["--grid", "MainCamera"], out positionals, optionalGrid);
Check(flags != null && flags["--grid"] == "", "bare --grid before a target keeps the default marker");
Check(positionals.SequenceEqual(["MainCamera"]), "bare --grid does not consume a positional target");

flags = Parse(["--grid", "--view=game"], out positionals, optionalGrid);
Check(flags != null && flags["--grid"] == "" && flags["--view"] == "game",
    "bare --grid does not consume the following flag");

flags = Parse(["--grid=-1"], out positionals, optionalGrid);
Check(flags != null && flags["--grid"] == "-1", "negative grid value reaches command validation");

flags = Parse(["--grid=abc"], out positionals, optionalGrid);
Check(flags != null && flags["--grid"] == "abc", "non-numeric grid value reaches command validation");

flags = Parse(["--real"], out positionals, optionalGrid);
Check(flags != null && flags["--real"] == "true", "ordinary bool flags keep their existing behavior");

flags = Parse(["--output"], out positionals, optionalGrid);
Check(flags == null, "ordinary required-value flags still reject a missing value");

// ── Levenshtein 镜像向量：与包侧 FuzzyHintTests 共享同一组值（大小写不敏感口径）。
// UnityCommandBase.LevenshteinDistance 与包 FuzzyHint.Distance 跨程序集互不可引用（NU-89），
// 两侧实现或向量漂移即红。探针暴露 protected 基成员。
Check(ParserProbe.Lev("kitten", "sitting") == 3, "lev kitten/sitting = 3");
Check(ParserProbe.Lev("repeat", "repete") == 2, "lev repeat/repete = 2");
Check(ParserProbe.Lev("Repeat", "repete") == 2, "lev Repeat/repete = 2 (case-insensitive)");
Check(ParserProbe.Lev("get_logs", "get_log") == 1, "lev get_logs/get_log = 1");
Check(ParserProbe.Lev("objct", "object") == 1, "lev objct/object = 1");
Check(ParserProbe.Lev("", "abc") == 3, "lev empty/a = len(a)");

// ── 失败披露的对象摘要行（NU-127）：Errors 之后的单行披露，计数加最后 3 个名字。逐条清单曾把
// 建场景脚本的真正错误挤出首屏。合成方式（截断数并入计数、>3 指向 --json、无名字不留空括号）在此锁定。
Check(ParserProbe.Objects(new List<string> { "A" }, 0) ==
      "Objects created/modified before the failure: 1 (A)", "objects summary: one name inline");
Check(ParserProbe.Objects(new List<string> { "A", "B", "C" }, 0) ==
      "Objects created/modified before the failure: 3 (A, B, C)", "objects summary: three names inline");
Check(ParserProbe.Objects(new List<string> { "A", "B", "C", "D", "E" }, 0) ==
      "Objects created/modified before the failure: 5 (last: C, D, E — the full list is in --json)",
    "objects summary: more than three keeps the last 3 and points at --json");
Check(ParserProbe.Objects(new List<string> { "A", "B", "C", "D" }, 12) ==
      "Objects created/modified before the failure: 16 (last: B, C, D — the full list is in --json) " +
      "[+12 creations not listed by the 200-entry budget]", "objects summary: truncated creations join the count and are disclosed");
Check(ParserProbe.Objects(new List<string>(), 3) ==
      "Objects created/modified before the failure: 3 [+3 creations not listed by the 200-entry budget]",
    "objects summary: no listed names leaves no empty parentheses");

// ── version 命令的事实来源（NU-129）：报出的版本必须就是 Directory.Build.props 打进程序集的那个；
// 协议版本与 Core 的请求/响应默认槽位同源；version 是已注册命令。
var cliAssemblyVersion = typeof(UnityUse.Cli.Commands.UnityCommandBase).Assembly.GetName().Version!;
var expectedVersion = $"{cliAssemblyVersion.Major}.{cliAssemblyVersion.Minor}.{cliAssemblyVersion.Build}";
Check(UnityUse.Cli.CliFramework.CliVersion.Version == expectedVersion,
    $"version reported ({UnityUse.Cli.CliFramework.CliVersion.Version}) == assembly version ({expectedVersion})");
Check(UnityUse.Cli.CliFramework.CliVersion.Build.StartsWith(UnityUse.Cli.CliFramework.CliVersion.Version, StringComparison.Ordinal),
    "build identity starts with the product version");
Check(UnityUse.Cli.CliFramework.CliVersion.ProtocolVersion == UnityUse.Core.Models.CommandRequest.CurrentProtocolVersion &&
      UnityUse.Cli.CliFramework.CliVersion.ProtocolVersion == new UnityUse.Core.Models.CommandRequest().ProtocolVersion &&
      UnityUse.Cli.CliFramework.CliVersion.ProtocolVersion == new UnityUse.Core.Models.CommandResponse().ProtocolVersion,
    "protocol version: CLI report == request slot == response slot");
Check(new UnityUse.Cli.CliFramework.CommandInterpreter().Commands.Any(c => c.Name == "version"),
    "version is a registered command");

// ── NU-174：--args 单独一个引号字符不再崩溃。NormalizeJsonArgs 对 1 字符串
// StartsWith/EndsWith 同一字符同时成立，[1..^1] 切负长度 → ArgumentOutOfRange
// 逃逸成 unexpected CLI error；现在落"Invalid JSON for --args"用法错误 + 退出 2
Check(ParserProbe.Normalize("\"") == "\"", "--args '\"' 单字符原样保留（不剥离不崩溃）");
Check(ParserProbe.Normalize("'") == "'", "--args \"'\" 单字符原样保留");
Check(ParserProbe.Normalize("'{}'") == "{}", "成对外层单引号仍剥离");
Check(ParserProbe.Normalize("\"{\\\"a\\\":1}\"") == "{\"a\":1}", "成对外层双引号 + 反斜杠转义仍归一");
{
    bool argsOk = true;
    var (noThrow, code) = ProbeExit(() => argsOk = ParserProbe.Args(null, "\"", out _));
    Check(noThrow && !argsOk && code == 2, "--args '\"' 报用法错误退出 2（不再抛 internal）");
    noThrow = ProbeExit(() => argsOk = ParserProbe.Args(null, "'", out _)).Item1;
    Check(noThrow && !argsOk, "--args \"'\" 同样落用法错误（不崩溃）");
    argsOk = true;
    ProbeExit(() => argsOk = ParserProbe.Args(null, "{\"n\":\"Enemy\"}", out var parsed));
    Check(argsOk, "合法 JSON --args 不回归");
}

// ── NU-175：单横线选项同样拆 =值（usage 明写 -t=<TypeName>，此前 -t=Button 报 Unknown option）──
Dictionary<string, string>? ParseShort(string[] args, out List<string> positionals) =>
    ParserProbe.Parse(
        args,
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "-t", "-r", "--type", "--regex" },
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "-r" },
        out positionals,
        optionalNumericFlags: null);

var sf = ParseShort(["-t=Button"], out var shortPos1);
Check(sf != null && sf["-t"] == "Button", "-t=Button 拆出值（与 usage 一致）");
Check(shortPos1.Count == 0, "-t=Button 不留位置参数");
sf = ParseShort(["-t", "Button"], out _);
Check(sf != null && sf["-t"] == "Button", "-t Button 空格形式不变");
sf = ParseShort(["--type=Button"], out _);
Check(sf != null && sf["--type"] == "Button", "--type=Button 不回归");
sf = ParseShort(["-t="], out _);
Check(sf != null && sf["-t"] == "", "-t= 空值与 --type= 同语义");
sf = ParseShort(["-r=false"], out _);
Check(sf != null && sf["-r"] == "false", "单横线 bool =false 生效（与 --flag=false 对齐）");
sf = ParseShort(["-r"], out _);
Check(sf != null && sf["-r"] == "true", "单横线 bool 开关不变");
sf = ParseShort(["-14568"], out var numPos);
Check(sf != null && numPos.SequenceEqual(["-14568"]), "裸负数仍是位置参数（不回归）");
{
    Dictionary<string, string>? unknownShort = new();
    ProbeExit(() => unknownShort = ParseShort(["-x=1"], out _));
    Check(unknownShort == null, "未知单横线 =值形式仍报 Unknown option（按选项名报）");
}

// ── NU-177：get_logs 文本模式业务失败冒泡（契约级，TS parity 基准）──
// Unity 侧拒绝（result.success=false + error）此前被渲染成 "Logs (0 entries):" 退出 0，
// 与 --json 模式（归一失败信封 + 退出 1）结论相反
(string stdoutText, string stderrText, int code) CaptureRender(string json)
{
    var outWriter = new StringWriter();
    var errWriter = new StringWriter();
    var savedOut = Console.Out;
    var savedErr = Console.Error;
    var savedCode = Environment.ExitCode;
    Console.SetOut(outWriter);
    Console.SetError(errWriter);
    Environment.ExitCode = 0;
    int code;
    try { GetLogsRenderProbe.Render(json); }
    finally
    {
        code = Environment.ExitCode;
        Console.SetOut(savedOut);
        Console.SetError(savedErr);
        Environment.ExitCode = savedCode;
    }
    return (outWriter.ToString(), errWriter.ToString(), code);
}

var bizFailJson = "{\"id\":\"t1\",\"success\":true,\"result\":{\"success\":false,\"error\":\"Invalid regex pattern: [\",\"logs\":[]}}";
var renderFail = CaptureRender(bizFailJson);
Check(renderFail.code == 1, "NU-177: result.success=false → 退出码 1（与 --json 一致）");
Check(renderFail.stderrText.Contains("Invalid regex pattern"), "NU-177: 业务失败消息进 stderr");
Check(!renderFail.stdoutText.Contains("Logs (0 entries)"), "NU-177: 不再渲染成假绿日志头");
var healthyJson = "{\"id\":\"t2\",\"success\":true,\"result\":{\"success\":true,\"total_matches\":1,\"logs\":[" +
                 "{\"level\":\"error\",\"message\":\"boom\",\"timestamp\":\"2026-12-15T00:00:00Z\"}]}}";
var renderOk = CaptureRender(healthyJson);
Check(renderOk.code == 0 && renderOk.stdoutText.Contains("Logs (1 entries)") && renderOk.stdoutText.Contains("boom"),
    "NU-177: 健康响应照常渲染，退出 0");

Console.WriteLine($"cli argument parsing: passed={checks - failures} failed={failures}");
return failures == 0 ? 0 : 1;

// 探针内跑一个会 WriteError 的动作，回报 (未抛异常, 退出码)；恢复原退出码防污染后续断言
(bool ok, int code) ProbeExit(Action act)
{
    var saved = Environment.ExitCode;
    Environment.ExitCode = 0;
    try { act(); return (true, Environment.ExitCode); }
    catch { return (false, Environment.ExitCode); }
    finally { Environment.ExitCode = saved; }
}

sealed class ParserProbe : UnityCommandBase
{
    public ParserProbe()
        : base("probe", "argument parser probe", "probe", _ => true, _ => { })
    {
    }

    public static Dictionary<string, string>? Parse(
        string[] args,
        HashSet<string> knownFlags,
        HashSet<string> boolFlags,
        out List<string> positionals,
        HashSet<string>? optionalNumericFlags) =>
        ParseFlags(args, knownFlags, boolFlags, out positionals, optionalNumericFlags);

    public static int Lev(string a, string b) => LevenshteinDistance(a, b);

    public static string Objects(List<string> names, int truncatedCreations) => FormatObjectsSummary(names, truncatedCreations);

    public static string Normalize(string argsJson) => NormalizeJsonArgs(argsJson);

    public static bool Args(string? argsFile, string? argsJson, out Dictionary<string, object>? scriptArgs) =>
        TryParseScriptArgs(argsFile, argsJson, out scriptArgs);
}

sealed class GetLogsRenderProbe : GetLogsCommand
{
    public static void Render(string json) => PrintLogs(json);
}
