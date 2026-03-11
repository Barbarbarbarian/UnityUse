using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityMcp.Server.Models;
using UnityMcp.Server.Services;

namespace UnityMcp.Server.Tools;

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

            var response = new ScanResponse
            {
                Pipes = pipeList.Select(p => new PipeInfo
                {
                    Name = p.Name,
                    ProjectName = p.ProjectName
                }).ToList()
            };

            var json = JsonSerializer.Serialize(response, UnityMcpJsonContext.Default.ScanResponse);
            Logger.Debug($"Scan result: {json}");
            return json;
        }
        catch (Exception ex)
        {
            Logger.Error("Scan failed", ex);
            var errorResponse = new ErrorResponse { Error = ex.Message };
            return JsonSerializer.Serialize(errorResponse, UnityMcpJsonContext.Default.ErrorResponse);
        }
    }

    [McpServerTool, Description("连接到指定的 Unity 编辑器。参数 pipe_name 是命名管道名称（从 scan 获取）。")]
    public async Task<string> Connect(string pipeName)
    {
        Logger.Debug($"Connect called, pipeName={pipeName}");

        if (string.IsNullOrEmpty(pipeName))
        {
            var errorResponse = new ConnectResponse
            {
                Success = false,
                Error = "pipe_name is required"
            };
            return JsonSerializer.Serialize(errorResponse, UnityMcpJsonContext.Default.ConnectResponse);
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
            return JsonSerializer.Serialize(response, UnityMcpJsonContext.Default.ConnectResponse);
        }
        catch (Exception ex)
        {
            Logger.Error("Connect failed", ex);
            var errorResponse = new ConnectResponse
            {
                Success = false,
                Error = ex.Message
            };
            return JsonSerializer.Serialize(errorResponse, UnityMcpJsonContext.Default.ConnectResponse);
        }
    }

    [McpServerTool, Description("断开与当前 Unity 编辑器的连接。")]
    public async Task<string> Disconnect()
    {
        Logger.Debug("Disconnect called");

        await _connection.DisconnectAsync();

        var response = new DisconnectResponse { Success = true };
        return JsonSerializer.Serialize(response, UnityMcpJsonContext.Default.DisconnectResponse);
    }
}