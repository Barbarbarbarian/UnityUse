using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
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

// 配置 MCP Server
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

Logger.Info($"MCP Server starting (stateless mode), log file: {Logger.LogFilePath}");
await builder.Build().RunAsync();