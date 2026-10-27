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
     Description("Scan for available Unity connections. By default only enumerates local named pipes (Editor instances) — no network access. With include_lan=true, additionally sends UDP probes across the LAN to discover remote Players (TCP endpoints; host/port included when remote); requires Enable Lan Discovery to be turned on in the Player-side UnityUseRuntimeServer (off by default), i.e. explicitly enabled on both ends.")]
    public string Scan([Description("Keyword to filter by project name (optional, substring match)")] string? query = null,
        [Description("Also discover LAN Players (UDP probes; requires Enable Lan Discovery on the Player side, default false)")] bool include_lan = false)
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
     Description("Pair with a Unity Editor. On success returns the project name, Unity version, render pipeline, current scene, play state, and package import form (junction info). No need to call again after pairing — other tools connect automatically. When this call CREATES the .unityuse config dir, the response carries connection_dir_note with the full path — verify it is your intended working root (the dir follows the process CWD) and add .unityuse/ to .gitignore.")]
    public async Task<string> Pair([Description("Named pipe name (e.g. 'unity_use_myproject'); for a remote Player pass 'host:port'. When omitted, auto-scans (local pipes only by default): auto-pairs only when exactly one usable connection is found; with multiple instances it errors and lists them")] string? pipe_name = null,
        [Description("Auto-scan also covers LAN Players (UDP probes; requires Enable Lan Discovery on the Player side, default false). When the target is known, passing host:port directly is simpler")] bool include_lan = false,
        [Description("Pairing token for a token-protected remote Player (set on its UnityUseRuntimeServer component). Stored in .unityuse/connection; only a one-time proof ever goes on the wire")] string? token = null)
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
            return await PairTcpAsync(connection, remoteHost, remotePort, token);
        }
        if (pipe_name != null && pipe_name.Contains(':'))
        {
            var parts = pipe_name.Split(':');
            if (parts.Length == 2 && int.TryParse(parts[1], out var explicitPort))
            {
                return await PairTcpAsync(connection, parts[0], explicitPort, token);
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

        // 保存配置（目录新建时拿到回显提示，填入响应供 agent 核对 CWD）
        var connectionDirNote = ConfigManager.SaveConnection(pipe_name);

        var response = new PairResponse
        {
            ConnectionDirNote = connectionDirNote,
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
    private async Task<string> PairTcpAsync(ConnectionManager connection, string host, int port, string? token)
    {
        Logger.Debug($"Pairing with remote player {host}:{port} (TCP)");
        var tcpResult = await connection.ConnectTcpAsync(host, port, includeAddons: true, token: token);
        if (!tcpResult.Success)
        {
            return JsonSerializer.Serialize(new PairResponse
            {
                Success = false,
                Error = tcpResult.Error
            }, JsonOptions);
        }

        var connectionDirNote = ConfigManager.SaveConnection(new ConnectionConfig
        {
            Name = $"{host}:{port}", Host = host, Port = port, Token = token
        });

        return JsonSerializer.Serialize(new PairResponse
        {
            ConnectionDirNote = connectionDirNote,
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
