using System.ComponentModel;
using UnityUse.Core.Services;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class DocsTools
{
    [McpServerTool(Title = "Workflow Guide", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("Get the UnityUse MCP workflow guide. **Important: call this tool before starting work to learn the usage flow**. When unsure how to get started with this MCP, call this tool for detailed workflow instructions.")]
    public string Workflow()
    {
        return DocCatalog.Get("workflow", "overview")
            ?? "# workflow guide unavailable";
    }

    [McpServerTool(Title = "UCMD Language Reference", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("Get the UCMD script language reference. **Recommended before writing your first script (no arguments returns a syntax crash course, including key differences from C#)**. UCMD is a C#-based scripting language — C# knowledge carries over; the sections cover only the deltas (behavioral differences from C#), the host API surface (built-ins, utility classes), safety restrictions, and addon authoring.")]
    public string ScriptRef([Description("Section: builtin (built-in variables/functions, type visibility, component API forms, PropUtils/DebugUtils/TmpUtils) / safety (safety restrictions) / addon (addon format) / csharp_diff (behavioral differences from C#). Default null returns the overview")] ScriptRefSection? section = null)
    {
        var key = section?.ToString().ToLowerInvariant();
        if (key != null)
        {
            var specific = DocCatalog.Get("script_ref", key);
            if (specific != null) return specific;
            throw new ArgumentException($"Unknown section '{key}'. Available: " +
                string.Join(", ", DocCatalog.ListSections("script_ref").Where(s => s != "overview")));
        }
        return DocCatalog.Get("script_ref", "overview") ?? "# script reference unavailable";
    }

    [McpServerTool(Title = "USL Language Reference", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("Get the USL (Unity Sequence Language) reference. **Call before writing your first sequence script (no arguments returns the crash course: minimal script, verb quick table, orchestration paradigm)**. USL is a deliberately tiny line-per-verb language — the reference section carries the full grammar: lexical rules, verb table, target syntax, frame semantics, waits, backends, error semantics.")]
    public string UslRef([Description("Section: reference (full language grammar) / examples (runnable sample scripts). Default null returns the overview")] UslRefSection? section = null)
    {
        var key = section?.ToString().ToLowerInvariant();
        if (key != null)
        {
            var specific = DocCatalog.Get("usl_ref", key);
            if (specific != null) return specific;
            throw new ArgumentException($"Unknown section '{key}'. Available: " +
                string.Join(", ", DocCatalog.ListSections("usl_ref").Where(s => s != "overview")));
        }
        return DocCatalog.Get("usl_ref", "overview") ?? "# usl reference unavailable";
    }













}