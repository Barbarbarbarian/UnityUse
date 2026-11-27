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

Console.WriteLine($"cli argument parsing: passed={checks - failures} failed={failures}");
return failures == 0 ? 0 : 1;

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
}
