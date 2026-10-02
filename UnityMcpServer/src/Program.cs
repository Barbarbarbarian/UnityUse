using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using UnityUse.Core.Services;

// 设置日志文件路径（在临时目录下）
Logger.LogFilePath = Path.Combine(Path.GetTempPath(), "unity_use_server.log");
Logger.DebugEnabled = false;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddConsole(consoleLogOptions =>
{
    // Configure all logs to go to stderr
    consoleLogOptions.LogToStandardErrorThreshold = LogLevel.Trace;
});

// 无状态模式：ConnectionManager 每次工具调用时创建实例，无需注册单例
// 参见 StatelessToolBase

// 配置 MCP Server。
// 不用 WithToolsFromAssembly 而是自发现 + 过滤：debug 档工具（click_ui / fill_input_field）
// 默认不注册，压缩 agent 的工具列表上下文。UNITYUSE_MCP_DEBUG 环境变量按需启用：
//   =1 / true / all      → debug 工具全开
//   =逗号名单            → 按名开（如 UNITYUSE_MCP_DEBUG=click_ui,capture_screenshot）
//   未设置               → 仅默认集
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools(DiscoverTools());

Logger.Info($"MCP Server starting (stateless mode), log file: {Logger.LogFilePath}");
await builder.Build().RunAsync();

static List<McpServerTool> DiscoverTools()
{
    // 与 WithToolsFromAssembly 同源的发现规则：[McpServerToolType] 类的 [McpServerTool] 方法。
    // 工具实例绑定到 Activator 创建的实例（工具类全部无状态，成员均为 static）。
    var tools = new List<McpServerTool>();
    foreach (var type in Assembly.GetExecutingAssembly().GetTypes())
    {
        if (type.GetCustomAttribute<McpServerToolTypeAttribute>() == null) continue;

        var instance = Activator.CreateInstance(type);
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (method.GetCustomAttribute<McpServerToolAttribute>() == null) continue;
            tools.Add(McpServerTool.Create(method, instance));
        }
    }

    var defaultOff = new HashSet<string>(StringComparer.Ordinal) { "click_ui", "fill_input_field" };
    var debugEnv = Environment.GetEnvironmentVariable("UNITYUSE_MCP_DEBUG")?.Trim();
    var enableAll = debugEnv is "1" or "true" or "all";
    var optIn = new HashSet<string>(
        (debugEnv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.Ordinal);

    return tools
        .Where(t => enableAll || !defaultOff.Contains(t.ProtocolTool.Name) || optIn.Contains(t.ProtocolTool.Name))
        .ToList();
}
