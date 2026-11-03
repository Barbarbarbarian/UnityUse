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
}
