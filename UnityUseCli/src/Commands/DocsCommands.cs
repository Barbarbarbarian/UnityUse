using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// workflow command - Print the UnityUse workflow guide (embedded, no Unity connection needed)
/// </summary>
public class WorkflowCommand : UnityCommandBase
{
    public WorkflowCommand() : base(
        name: "workflow",
        description: "Print the UnityUse workflow guide (embedded; works offline)",
        usage: "workflow",
        detailDescription: @"Print the UnityUse workflow guide: tool tiers, pairing, explore → execute →
verify loop, compilation loop, and typical recipes. Content is embedded in the
binary — no Unity connection and no skill package needed.

Examples:
- workflow",
        validator: _ => true,
        action: _ => Console.WriteLine(DocCatalog.Get("workflow", "overview") ?? "# workflow guide unavailable"))
    {
    }
}

/// <summary>
/// script_ref command - Print UCMD language reference sections (embedded)
/// </summary>
public class ScriptRefCommand : UnityCommandBase
{
    public ScriptRefCommand() : base(
        name: "script_ref",
        description: "Print UCMD language reference (embedded; section optional)",
        usage: "script_ref [section]",
        detailDescription: @"Print UCMD language reference content. Without an argument prints the
overview (crash course + section index); with a section name prints the
full chapter. Same source files the MCP script_ref tool serves.

Sections:
- basic     variable declarations, operators, type conversion, method calls
- types     data types, arrays, anonymous objects, assembly & type access scope
- control   do-while, switch, complete examples
- builtin   built-in variables/functions, PropUtils, DebugUtils
- csharp_diff  behavioral differences from C# (unsupported features, semantics, error shapes)
- safety    safety model, blocked categories, execution limits
- addon     Addon file format and programmatic invocation

Examples:
- script_ref                  # overview (crash course + section index)
- script_ref safety           # full safety chapter (sandbox/limits)",
        validator: args => args.Length <= 1,
        action: args => Console.Write(DocsCommandHelper.Resolve("script_ref", args.FirstOrDefault())))
    {
    }
}

/// <summary>
/// usl_ref command - Print UIS input-script language reference sections (embedded)
/// </summary>
public class UslRefCommand : UnityCommandBase
{
    public UslRefCommand() : base(
        name: "usl_ref",
        description: "Print UIS input-script language reference (embedded; section optional)",
        usage: "usl_ref [section]",
        detailDescription: @"Print UIS (Unity Input Script) language reference. Without an argument prints
the mechanical overview; with a section name prints the full chapter. Same
source files the MCP usl_ref tool serves.

Sections:
- verbs      all verbs and frame semantics
- targeting  target syntax and coordinate system
- timing     frame semantics and timing principles
- waits      wait primitives
- errors     the four error elements and severity
- backends   dispatch / injected backend capabilities
- examples   complete examples

Examples:
- usl_ref                     # overview (section index)
- usl_ref verbs               # full verb table",
        validator: args => args.Length <= 1,
        action: args => Console.Write(DocsCommandHelper.Resolve("usl_ref", args.FirstOrDefault())))
    {
    }
}

/// <summary>Doc commands shared resolution: exact section, else overview, else unknown-section error.</summary>
internal static class DocsCommandHelper
{
    public static string Resolve(string tool, string? section)
    {
        if (string.IsNullOrWhiteSpace(section))
            return DocCatalog.Get(tool, "overview") ?? $"# {tool} reference unavailable";

        var content = DocCatalog.Get(tool, section);
        if (content != null) return content;

        var available = string.Join(", ", DocCatalog.ListSections(tool).Where(s => s != "overview"));
        return $"Unknown section '{section}'. Available: {available}";
    }
}
