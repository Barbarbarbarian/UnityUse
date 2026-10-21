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
    [McpServerTool(Title = "Scan Unity Editors", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("扫描可用的 Unity 连接。默认只枚举本机的命名管道（编辑器实例）——不触网。include_lan=true 时额外向局域网发 UDP 探测发现远程 Player（TCP 端点，remote 时附带 host/port）；需 Player 侧 UnityUseRuntimeServer 开启 Enable Lan Discovery（默认关），两端显式开启。")]
    public string Scan([Description("按项目名称过滤的关键字（可选，子串匹配）")] string? query = null,
        [Description("附带局域网 Player 发现（UDP 探测；Player 侧需开启 Enable Lan Discovery，默认 false）")] bool include_lan = false)
    {
        Logger.Debug($"Scan called, query={query}, include_lan={include_lan}");

        try
        {
            using var connection = new ConnectionManager();
            var pipeList = connection.ScanPipes(query, includeLan: include_lan);
            Logger.Debug($"Scan found {pipeList.Count} pipes");

            var response = new Models.ScanResponse
            {
                Pipes = pipeList.Select(p => new Models.PipeInfo
                {
                    Name = p.Name,
                    ProjectName = p.ProjectName,
                    // 远程 Player 的 TCP 端点:pair 远程分支与 agent 显式构造连接目标的原料
                    // (此前模型里有这两个字段却从不填充,远程实例在 scan 里"看得见连不上")
                    Host = p.Host,
                    Port = p.Port,
                    IsRemote = p.IsRemote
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

    [McpServerTool(Title = "Pair Unity Editor", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false),
     Description("配对 Unity 编辑器。配对成功返回项目名、Unity 版本、渲染管线、当前场景、播放状态与 package 导入形态（junction 信息）。配对后无需再次调用，其他工具会自动连接。")]
    public async Task<string> Pair([Description("命名管道名称（如 'unity_use_myproject'）；远程 Player 为 'host:port'。省略时自动扫描（默认仅本机管道）：仅当发现一个可用连接时自动配对，多个实例时报错并列出名单")] string? pipe_name = null,
        [Description("自动扫描附带局域网 Player（UDP 探测；Player 侧需开启 Enable Lan Discovery，默认 false）。已知目标时直接传 host:port 更简单")] bool include_lan = false)
    {
        Logger.Debug($"Pair called, pipe_name={pipe_name}, include_lan={include_lan}");

        // 如果没有提供 pipe_name，自动扫描（默认仅本机管道；include_lan 才发 UDP 探测）
        string? remoteHost = null;
        var remotePort = 0;
        if (string.IsNullOrEmpty(pipe_name))
        {
            Logger.Debug("No pipe specified, auto-scanning...");

            using var scanConnection = new ConnectionManager();
            var pipes = scanConnection.ScanPipes(null, includeLan: include_lan);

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

            pipe_name = singlePipeName;
            Logger.Debug($"Auto-pairing with single instance: {pipe_name}");

            // 远程 Player(UDP beacon 发现):Name 是项目名,当管道名连必然超时——
            // 走 TCP 分支(与 CLI pair 同款);此前 MCP 只能配对本地编辑器
            if (pipes[0].IsRemote && !string.IsNullOrEmpty(pipes[0].Host) && pipes[0].Port.HasValue)
            {
                remoteHost = pipes[0].Host;
                remotePort = pipes[0].Port.Value;
            }
        }

        // 验证连接（includeAddons=true：让 Unity 端在 ping 响应中附带 addon 列表）
        using var connection = new ConnectionManager();

        // 远程 Player 的两种形态:beacon 自动发现的 TCP 端点 / 显式 pair("host:port")
        if (remoteHost != null)
        {
            return await PairTcpAsync(connection, remoteHost, remotePort);
        }
        if (pipe_name != null && pipe_name.Contains(':'))
        {
            var parts = pipe_name.Split(':');
            if (parts.Length == 2 && int.TryParse(parts[1], out var explicitPort))
            {
                return await PairTcpAsync(connection, parts[0], explicitPort);
            }
        }

        var result = await connection.ConnectAsync(pipe_name, includeAddons: true);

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
        ConfigManager.SaveConnection(pipe_name);

        var response = new PairResponse
        {
            Success = true,
            ProjectName = result.ProjectName,
            UnityVersion = result.UnityVersion,
            RenderPipeline = result.RenderPipeline,
            CurrentScene = result.CurrentScene,
            IsPlaying = result.IsPlaying,
            RunInBackground = result.RunInBackground,
            EditorInteractionMode = result.EditorInteractionMode,
            PackageIsLink = result.PackageIsLink,
            PackagePath = result.PackagePath,
            PipeName = pipe_name,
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
    /// 配对远程 Player(TCP):连接验证 → 保存 host:port 配置 → 构造响应。
    /// 与 CLI PairCommand 的远程分支同款语义。
    /// </summary>
    private async Task<string> PairTcpAsync(ConnectionManager connection, string host, int port)
    {
        Logger.Debug($"Pairing with remote player {host}:{port} (TCP)");
        var tcpResult = await connection.ConnectTcpAsync(host, port, includeAddons: true);
        if (!tcpResult.Success)
        {
            return JsonSerializer.Serialize(new PairResponse
            {
                Success = false,
                Error = tcpResult.Error
            }, JsonOptions);
        }

        ConfigManager.SaveConnection($"{host}:{port}");

        return JsonSerializer.Serialize(new PairResponse
        {
            Success = true,
            ProjectName = tcpResult.ProjectName,
            UnityVersion = tcpResult.UnityVersion,
            RenderPipeline = tcpResult.RenderPipeline,
            CurrentScene = tcpResult.CurrentScene,
            IsPlaying = tcpResult.IsPlaying,
            RunInBackground = tcpResult.RunInBackground,
            EditorInteractionMode = tcpResult.EditorInteractionMode,
            PackageIsLink = tcpResult.PackageIsLink,
            PackagePath = tcpResult.PackagePath,
            PipeName = $"{host}:{port}",
            ProjectPath = tcpResult.ProjectPath
        }, JsonOptions);
    }

    /// <summary>
    /// 从管道名称提取项目名
    /// </summary>
    private static string ExtractProjectName(string pipe_name)
    {
        const string Prefix = "unity_use_";
        if (pipe_name.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return pipe_name.Substring(Prefix.Length);
        }
        return pipe_name;
    }
}
