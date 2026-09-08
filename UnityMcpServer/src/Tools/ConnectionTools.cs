using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UnityUse.Core.Models;
using UnityUse.Core.Services;
using UnityUse.Mcp.Server.Models;

namespace UnityUse.Mcp.Server.Tools;

[McpServerToolType]
public class ConnectionTools : StatelessToolBase
{
    [McpServerTool, Description("扫描可用的 Unity 编辑器连接。返回所有正在运行的 Unity 编辑器的命名管道列表。可选参数 query 用于过滤项目名称。")]
    public string Scan(string? query = null)
    {
        Logger.Debug($"Scan called, query={query}");

        try
        {
            using var connection = new ConnectionManager();
            var pipes = connection.ScanPipes(query);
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

            var json = JsonSerializer.Serialize(response, JsonOptions);
            Logger.Debug($"Scan result: {json}");
            return json;
        }
        catch (Exception ex)
        {
            Logger.Error("Scan failed", ex);
            return Error(ex.Message);
        }
    }

    [McpServerTool, Description("配对 Unity 编辑器。参数 pipe_name 是命名管道名称（可选）。如果不提供则自动扫描：仅当发现一个可用连接时自动配对，否则报错。配对后无需再次调用，其他工具会自动连接。")]
    public async Task<string> Pair(string? pipeName = null)
    {
        Logger.Debug($"Pair called, pipeName={pipeName}");

        // 如果没有提供 pipeName，自动扫描
        if (string.IsNullOrEmpty(pipeName))
        {
            Logger.Debug("No pipe specified, auto-scanning...");

            using var scanConnection = new ConnectionManager();
            var pipes = scanConnection.ScanPipes(null).ToList();

            if (pipes.Count == 0)
            {
                var errorResponse = new PairResponse
                {
                    Success = false,
                    Error = "No Unity instances found. Please ensure Unity is running with the MCP package loaded."
                };
                return JsonSerializer.Serialize(errorResponse, JsonOptions);
            }

            if (pipes.Count > 1)
            {
                var projectNames = pipes.Select(p => p.ProjectName).ToList();
                var errorResponse = new PairResponse
                {
                    Success = false,
                    Error = $"Multiple Unity instances found ({pipes.Count}): {string.Join(", ", projectNames)}. Please specify pipe_name to pair with a specific instance."
                };
                return JsonSerializer.Serialize(errorResponse, JsonOptions);
            }

            // 只有一个实例
            var singlePipeName = pipes[0].Name;

            // 检查是否有之前保存的配对，且项目名是否变化
            var savedConfig = ConfigManager.LoadConnection();
            var savedName = savedConfig?.Name;
            if (!string.IsNullOrEmpty(savedName) && savedName != singlePipeName)
            {
                var oldProject = ExtractProjectName(savedName);
                var newProject = pipes[0].ProjectName;
                var errorResponse = new PairResponse
                {
                    Success = false,
                    Error = $"Project name changed from '{oldProject}' to '{newProject}'. Please run 'pair(pipe_name: \"{singlePipeName}\")' to confirm pairing with the new project."
                };
                return JsonSerializer.Serialize(errorResponse, JsonOptions);
            }

            pipeName = singlePipeName;
            Logger.Debug($"Auto-pairing with single instance: {pipeName}");
        }

        // 验证连接（includeAddons=true：让 Unity 端在 ping 响应中附带 addon 列表）
        using var connection = new ConnectionManager();
        var result = await connection.ConnectAsync(pipeName, includeAddons: true);

        if (!result.Success)
        {
            var errorResponse = new PairResponse
            {
                Success = false,
                Error = result.Error
            };
            return JsonSerializer.Serialize(errorResponse, JsonOptions);
        }

        // 保存配置
        ConfigManager.SaveConnection(pipeName);

        var response = new PairResponse
        {
            Success = true,
            ProjectName = result.ProjectName,
            UnityVersion = result.UnityVersion,
            RenderPipeline = result.RenderPipeline,
            CurrentScene = result.CurrentScene,
            IsPlaying = result.IsPlaying,
            RunInBackground = result.RunInBackground,
            PipeName = pipeName,
            ProjectPath = result.ProjectPath
        };

        // addon 列表已由 Unity 端在 ping(include_addons=true) 响应中附带（仅 Editor 才有）
        if (result.Addons != null && result.Addons.Count > 0)
        {
            response.Addons = result.Addons.Select(a => new Models.AddonBrief
            {
                Name = a.Name,
                Description = a.Description,
                Category = a.Category
            }).ToList();
        }

        return JsonSerializer.Serialize(response, JsonOptions);
    }

    /// <summary>
    /// 从管道名称提取项目名
    /// </summary>
    private static string ExtractProjectName(string pipeName)
    {
        const string Prefix = "unity_use_";
        if (pipeName.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return pipeName.Substring(Prefix.Length);
        }
        return pipeName;
    }
}
