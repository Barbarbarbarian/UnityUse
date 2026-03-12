using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UnityMcp.Server.Services;

// 设置日志文件路径（在临时目录下）
Logger.LogFilePath = Path.Combine(Path.GetTempPath(), "unity_mcp_server.log");
Logger.DebugEnabled = true;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddConsole(consoleLogOptions =>
{
    // Configure all logs to go to stderr
    consoleLogOptions.LogToStandardErrorThreshold = LogLevel.Trace;
});

// 注册服务
builder.Services.AddSingleton<IConnectionManager, ConnectionManager>();

// 配置 MCP Server
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

Logger.Info($"MCP Server starting, log file: {Logger.LogFilePath}");
await builder.Build().RunAsync();