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
mechanical overview (section index with previews); with a section name prints
the full chapter. Same source files the MCP script_ref tool serves.

Sections:
- basic    变量声明、运算符、类型转换、方法调用
- types    数据类型、数组、匿名对象、程序集与类型访问范围
- control  控制流与完整示例
- builtin  内置变量/函数、PropUtils、DebugUtils
- safety   安全限制、执行限制、语言限制定界表
- addon    Addon 文件格式与编程调用

Examples:
- script_ref                  # overview (section index)
- script_ref safety           # full safety chapter (sandbox/limits/language table)",
        validator: args => args.Length <= 1,
        action: args => Console.Write(DocsCommandHelper.Resolve("script_ref", args.FirstOrDefault())))
    {
    }
}

/// <summary>
/// uis_ref command - Print UIS input-script language reference sections (embedded)
/// </summary>
public class UisRefCommand : UnityCommandBase
{
    public UisRefCommand() : base(
        name: "uis_ref",
        description: "Print UIS input-script language reference (embedded; section optional)",
        usage: "uis_ref [section]",
        detailDescription: @"Print UIS (Unity Input Script) language reference. Without an argument prints
the mechanical overview; with a section name prints the full chapter. Same
source files the MCP uis_ref tool serves.

Sections:
- verbs      全部动词与帧语义
- targeting  目标语法与坐标系
- timing     帧语义与时序原则
- waits      等待原语
- errors     错误四要素与严重度
- backends   dispatch / injected 后端能力
- examples   完整示例

Examples:
- uis_ref                     # overview (section index)
- uis_ref verbs               # full verb table",
        validator: args => args.Length <= 1,
        action: args => Console.Write(DocsCommandHelper.Resolve("uis_ref", args.FirstOrDefault())))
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
