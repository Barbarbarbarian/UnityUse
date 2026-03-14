using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityUse.Core.Models;
using UnityUse.Core.Services;
using UnityUse.Mcp.Server.Models;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class ConnectionTools
{
    private readonly IConnectionManager _connection;

    public ConnectionTools(IConnectionManager connection)
    {
        _connection = connection;
        Logger.Debug("ConnectionTools constructed");
    }

    [McpServerTool, Description("扫描可用的 Unity 编辑器连接。返回所有正在运行的 Unity 编辑器的命名管道列表。可选参数 query 用于过滤项目名称。")]
    public string Scan(string? query = null)
    {
        Logger.Debug($"Scan called, query={query}");

        try
        {
            var pipes = _connection.ScanPipes(query);
            var pipeList = pipes.ToList();
            Logger.Debug($"Scan found {pipeList.Count} pipes");

            var response = new Models.ScanResponse
            {
                Pipes = pipeList.Select(p => new Models.PipeInfo
                {
                    Name = p.Name,
                    ProjectName = p.ProjectName
                }).ToList()
            };

            var json = JsonSerializer.Serialize(response);
            Logger.Debug($"Scan result: {json}");
            return json;
        }
        catch (Exception ex)
        {
            Logger.Error("Scan failed", ex);
            var errorResponse = new ErrorResponse { Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse);
        }
    }

    [McpServerTool, Description("连接到 Unity 编辑器。参数 pipe_name 是命名管道名称（可选）。如果不提供则自动扫描：仅当发现一个可用连接时自动连接，否则报错。")]
    public async Task<string> Connect(string? pipeName = null)
    {
        Logger.Debug($"Connect called, pipeName={pipeName}");

        // 如果没有提供 pipeName，自动扫描
        if (string.IsNullOrEmpty(pipeName))
        {
            Logger.Debug("No pipe specified, auto-scanning...");

            var pipes = _connection.ScanPipes(null).ToList();

            if (pipes.Count == 0)
            {
                var errorResponse = new ConnectResponse
                {
                    Success = false,
                    Error = "No Unity instances found. Please ensure Unity is running with the MCP package loaded."
                };
                return JsonSerializer.Serialize(errorResponse);
            }

            if (pipes.Count > 1)
            {
                var projectNames = pipes.Select(p => p.ProjectName).ToList();
                var errorResponse = new ConnectResponse
                {
                    Success = false,
                    Error = $"Multiple Unity instances found ({pipes.Count}): {string.Join(", ", projectNames)}. Please specify pipe_name to connect to a specific instance."
                };
                return JsonSerializer.Serialize(errorResponse);
            }

            // 只有一个，自动使用
            pipeName = pipes[0].Name;
            Logger.Debug($"Auto-connecting to single instance: {pipeName}");
        }

        try
        {
            var result = await _connection.ConnectAsync(pipeName);
            var response = new ConnectResponse
            {
                Success = result.Success,
                ProjectName = result.ProjectName,
                UnityVersion = result.UnityVersion,
                Error = result.Error
            };
            return JsonSerializer.Serialize(response);
        }
        catch (Exception ex)
        {
            Logger.Error("Connect failed", ex);
            var errorResponse = new ConnectResponse
            {
                Success = false,
                Error = ex.Message
            };
            return JsonSerializer.Serialize(errorResponse);
        }
    }

    [McpServerTool, Description("断开与当前 Unity 编辑器的连接。")]
    public async Task<string> Disconnect()
    {
        Logger.Debug("Disconnect called");

        await _connection.DisconnectAsync();

        var response = new Models.DisconnectResponse { Success = true };
        return JsonSerializer.Serialize(response);
    }
}
