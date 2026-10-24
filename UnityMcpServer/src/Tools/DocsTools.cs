using System.ComponentModel;
using UnityUse.Core.Services;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class DocsTools
{
    [McpServerTool(Title = "Workflow Guide", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("获取 UnityUse MCP 的工作流程指南。**重要：在开始工作前先调用此工具了解使用流程**。当你不知道如何开始使用这个 MCP 时，调用此工具获取详细的使用流程说明。")]
    public string Workflow()
    {
        return DocCatalog.Get("workflow", "overview")
            ?? "# workflow guide unavailable";
    }

    [McpServerTool(Title = "UCMD Language Reference", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("获取 UCMD 脚本语言参考。**首次编写脚本前建议调用（无参数返回语法速览，含与 C# 的关键差异）**。涵盖变量声明、控制流、类型系统、内置函数、安全限制、插件编写。")]
    public string ScriptRef([Description("章节选择：basic（基础语法）/ types（类型系统）/ control（控制流）/ builtin（内置函数）/ safety（安全限制）/ addon（Addon 格式）/ language（语言支持定界与已知陷阱）。默认 null 返回速览")] ScriptRefSection? section = null)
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

    [McpServerTool(Title = "UIS Language Reference", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("获取 UIS 输入脚本语言参考。**首次编写输入脚本前调用（无参数返回完整速览——UIS 是刻意保持微小的语言，速览即全部语法）**。")]
    public string UslRef([Description("章节选择：verbs（动词）/ targeting（目标定位）/ timing（时间）/ waits（等待）/ errors（错误处理）/ backends（后端）/ examples（示例）。默认 null 返回完整速览")] UslRefSection? section = null)
    {
        var key = section?.ToString().ToLowerInvariant();
        if (key != null)
        {
            var specific = DocCatalog.Get("usl_ref", key);
            if (specific != null) return specific;
            throw new ArgumentException($"Unknown section '{key}'. Available: " +
                string.Join(", ", DocCatalog.ListSections("usl_ref").Where(s => s != "overview")));
        }
        return DocCatalog.Get("usl_ref", "overview") ?? "# uis reference unavailable";
    }













}