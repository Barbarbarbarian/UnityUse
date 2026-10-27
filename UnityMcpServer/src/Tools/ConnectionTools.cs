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
     Description("Scan for available Unity connections with live metadata: each instance is pinged (parallel) so the result carries project_path, unity_version, is_editor and responding — pair accepts a project path as the target, which is the reliable selector when several editors are open. Instances are identified by project_path; the underlying pipe name is an internal implementation detail (path-derived hash) and is only included with include_pipe_name=true for diagnostics. By default only enumerates local named pipes (Editor instances) — no network access. With include_lan=true, additionally sends UDP probes across the LAN to discover remote Players (TCP endpoints; host/port included when remote); requires Enable Lan Discovery to be turned on in the Player-side UnityUseRuntimeServer (off by default), i.e. explicitly enabled on both ends. responding=false means a socket file exists but nobody answers (blocked main loop or a half-dead process).")]
    public async Task<string> Scan([Description("Keyword to filter by project name, project path, or pipe name substring (optional)")] string? query = null,
        [Description("Also discover LAN Players (UDP probes; requires Enable Lan Discovery on the Player side, default false)")] bool include_lan = false,
        [Description("Diagnostics escape hatch: include the internal pipe name (a path-derived hash). Agents identify instances by project_path — the pipe name is an implementation detail (default false)")] bool include_pipe_name = false)
    {
        Logger.Debug($"Scan called, query={query}, include_lan={include_lan}");

        try
        {
            using var connection = new ConnectionManager();
            var pipeList = await connection.ScanPipesEnrichedAsync(query, includeLan: include_lan);
            Logger.Debug($"Scan found {pipeList.Count} pipes");

            var response = new Models.ScanResponse
            {
                Pipes = pipeList.Select(p => new Models.PipeInfo
                {
                    // 管道名是内部实现细节（路径哈希派生，agent 无需理解）：默认不出现在
                    // 输出里，仅诊断用途显式请求时填充（WhenWritingNull 会省略 null 字段）
                    Name = include_pipe_name ? p.Name : null,
                    ProjectName = p.ProjectName,
                    // 远程 Player 的 TCP 端点:pair 远程分支与 agent 显式构造连接目标的原料
                    // (此前模型里有这两个字段却从不填充,远程实例在 scan 里"看得见连不上")
                    Host = p.Host,
                    Port = p.Port,
                    IsRemote = p.IsRemote,
                    // ping 富化（2026-10-27 路径寻址）：路径寻址与多编辑器消歧的原料
                    ProjectPath = p.ProjectPath,
                    UnityVersion = p.UnityVersion,
                    IsEditor = p.IsEditor,
                    Responding = p.Responding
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
     Description("Pair with a Unity instance. On success returns the project name and path, Unity version, render pipeline, current scene, play state, and package import form (junction info). No need to call again after pairing — other tools connect automatically, and a saved pairing self-heals across pipe renames by project path. Target selection: project_path is the RELIABLE selector (this server's working directory is NOT your project) — pass it whenever more than one editor may be running. Accepts a project root path (exact, path suffix like 'Dev/MyGame', or just the project folder name), a full pipe name (legacy form, kept for old saved configs — scan no longer lists pipe names; use project_path), or 'host:port' for a remote Player. When both are omitted, auto-pairs only when exactly one instance is live. When this call CREATES the .unityuse config dir, the response carries connection_dir_note with the full path — verify it is your intended working root and add .unityuse/ to .gitignore.")]
    public async Task<string> Pair([Description("Legacy form: full pipe name (e.g. 'unity_use_myproject_a1b2c3d4' — still accepted for old saved configs; scan no longer lists pipe names). For a remote Player pass 'host:port'. Precedence: host:port syntax > project_path > pipe_name")] string? pipe_name = null,
        [Description("Unity project root path (or its tail / folder name) — preferred over pipe_name when several editors are open; resolved against the live instances' pinged project paths")] string? project_path = null,
        [Description("Auto-scan also covers LAN Players (UDP probes; requires Enable Lan Discovery on the Player side, default false). When the target is known, passing host:port directly is simpler")] bool include_lan = false,
        [Description("Pairing token for a token-protected remote Player (set on its UnityUseRuntimeServer component). Stored in .unityuse/connection; only a one-time proof ever goes on the wire")] string? token = null)
    {
        Logger.Debug($"Pair called, pipe_name={pipe_name}, project_path={project_path}, include_lan={include_lan}");

        var selectedArg = project_path ?? pipe_name;
        string? remoteHost = null;
        var remotePort = 0;

        // host:port 语法探测不需要扫描
        if (selectedArg != null && PairingPolicy.TrySplitHostPort(selectedArg, out var explicitHost, out var explicitPort))
        {
            using var direct = new ConnectionManager();
            return await PairTcpAsync(direct, explicitHost, explicitPort, token);
        }

        using var connection = new ConnectionManager();

        if (selectedArg != null)
        {
            // 显式目标：富化扫描后统一解析（管道名/工程路径/项目名）。MCP 进程 cwd 不代表
            // 项目，不做 cwd 包含消歧——显式参数本身就是选择器
            var probed = await connection.ScanPipesEnrichedAsync(null, includeLan: include_lan);
            var target = PairingPolicy.Resolve(selectedArg, probed, cwd: null);
            switch (target.Kind)
            {
                case PairTargetKind.None:
                    return JsonSerializer.Serialize(new PairResponse
                    {
                        Success = false,
                        Error = "No Unity instances found. Please ensure Unity is running with the MCP package loaded."
                    }, JsonOptions);
                case PairTargetKind.NotFound:
                    return JsonSerializer.Serialize(new PairResponse
                    {
                        Success = false,
                        Error = $"No live instance matches '{selectedArg}'. Live instance(s):\n{PairingPolicy.FormatCandidates(probed)}\n" +
                                "Accepted: full pipe name | project path (exact/suffix/basename) | host:port"
                    }, JsonOptions);
                case PairTargetKind.Ambiguous:
                    return JsonSerializer.Serialize(new PairResponse
                    {
                        Success = false,
                        Error = $"{target.Candidates.Count} live instances match '{selectedArg}' — specify one: " +
                                $"pair(project_path: \"<project-path>\")\n{PairingPolicy.FormatCandidates(target.Candidates)}"
                    }, JsonOptions);
            }

            var chosen = target.Pipe!;
            if (chosen.IsRemote && !string.IsNullOrEmpty(chosen.Host) && chosen.Port.HasValue)
            {
                remoteHost = chosen.Host;
                remotePort = chosen.Port.Value;
            }
            else
            {
                selectedArg = chosen.Name;
            }
        }
        else
        {
            // 自动扫描（默认仅本机管道；include_lan 才发 UDP 探测）
            Logger.Debug("No target specified, auto-scanning...");
            var pipes = await connection.ScanPipesEnrichedAsync(null, includeLan: include_lan);

            if (pipes.Count == 0)
            {
                return JsonSerializer.Serialize(new PairResponse
                {
                    Success = false,
                    Error = "No Unity instances found. Please ensure Unity is running with the MCP package loaded."
                }, JsonOptions);
            }

            if (pipes.Count > 1)
            {
                return JsonSerializer.Serialize(new PairResponse
                {
                    Success = false,
                    Error = $"Multiple Unity instances found ({pipes.Count}) — this server's working directory does not identify a project. Specify one:\n" +
                            $"{PairingPolicy.FormatCandidates(pipes)}\nUse pair(project_path: \"<project-path>\") to select."
                }, JsonOptions);
            }

            var pipe = pipes[0];

            // 项目变更守卫：保存的配置指向别的工程时要求显式确认。同一工程的改名迁移
            // （包升级换哈希名）不算变更——按 project_path 精确比较，旧配置退化按基名
            var savedConfig = ConfigManager.LoadConnection();
            if (savedConfig != null && !savedConfig.IsTcp && !string.IsNullOrEmpty(savedConfig.Name) &&
                !IsSameProject(savedConfig, pipe))
            {
                var oldProject = PipeName.BaseNameOf(savedConfig.Name);
                return JsonSerializer.Serialize(new PairResponse
                {
                    Success = false,
                    Error = $"Project identity changed from '{oldProject}' to '{pipe.ProjectName}'. " +
                            $"Please run 'pair(project_path: \"{pipe.ProjectPath ?? pipe.Name}\")' to confirm pairing with the new project."
                }, JsonOptions);
            }

            if (pipe.IsRemote && !string.IsNullOrEmpty(pipe.Host) && pipe.Port.HasValue)
            {
                // 远程 Player(UDP beacon 发现):Name 是项目名,当管道名连必然超时——走 TCP 分支
                remoteHost = pipe.Host;
                remotePort = pipe.Port.Value;
            }
            else
            {
                selectedArg = pipe.Name;
            }
        }

        // 远程 Player 的两种形态:beacon 自动发现的 TCP 端点 / 显式 pair("host:port")
        if (remoteHost != null)
        {
            return await PairTcpAsync(connection, remoteHost, remotePort, token);
        }

        // 验证连接（includeAddons=true：让 Unity 端在 ping 响应中附带 addon 列表）。
        // remoteHost 为 null 则上方两个分支必然已给 selectedArg 赋了管道名（路径分析推不出，断言之）
        var result = await connection.ConnectAsync(selectedArg!, includeAddons: true);

        if (!result.Success)
        {
            return JsonSerializer.Serialize(new PairResponse
            {
                Success = false,
                Error = result.Error
            }, JsonOptions);
        }

        // 保存配置（目录新建时拿到回显提示，填入响应供 agent 核对 CWD）。
        // selectedArg 与上方 ConnectAsync 同理：走到这里必已赋管道名（路径分析推不出，断言之）
        var connectionDirNote = ConfigManager.SaveConnection(new ConnectionConfig
        {
            Name = selectedArg!,
            Token = token,
            ProjectPath = result.ProjectPath
        });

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
            PipeName = selectedArg,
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

    /// <summary>保存的配置与扫描到的实例是否同一目标（名字相等 / project_path 相等 / 旧配置退化基名相等）。</summary>
    private static bool IsSameProject(ConnectionConfig saved, UnityUse.Core.Models.PipeInfo pipe)
    {
        if (saved.Name == pipe.Name) return true;
        if (!string.IsNullOrEmpty(saved.ProjectPath) && !string.IsNullOrEmpty(pipe.ProjectPath))
            return PipeName.SamePath(saved.ProjectPath, pipe.ProjectPath);
        return string.Equals(PipeName.BaseNameOf(saved.Name), PipeName.BaseNameOf(pipe.Name),
            StringComparison.OrdinalIgnoreCase);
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
            Name = $"{host}:{port}", Host = host, Port = port, Token = token, ProjectPath = tcpResult.ProjectPath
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
}
