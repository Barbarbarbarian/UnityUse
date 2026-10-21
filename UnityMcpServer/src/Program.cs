using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using UnityUse.Core.Services;

// 文件日志与 DEBUG 级由环境变量控制，默认全关（行为变化：原先无条件写
// unity-use-server.log，但 Debug 关着时文件里只有启动行，无人读还占路径）。
// 连字符命名避开 unity_use_* 管道枚举通配——同目录普通文件撞上会被
// 当成幻影编辑器实例（2026-10-21）
Logger.ConfigureFromEnv("mcpserver");

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddConsole(consoleLogOptions =>
{
    // Configure all logs to go to stderr
    consoleLogOptions.LogToStandardErrorThreshold = LogLevel.Trace;
});

// 无状态模式：ConnectionManager 每次工具调用时创建实例，无需注册单例
// 参见 StatelessToolBase

// 配置 MCP Server。
// 与 CLI/DSH 插件保持同一套工具面：全部工具注册，不做 debug 档分层
// （分层曾使 MCP 与其他宿主的工具面不一致；实测工作流中 UI 交互工具是必需项）。
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools(DiscoverTools());

Logger.Info($"MCP Server starting (stateless mode), file logging: {Logger.LogFilePath ?? "disabled (set UNITYUSE_LOG_FILE)"}");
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

    return tools;
}
