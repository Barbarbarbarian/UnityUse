using System.Linq;
using UnityUse.Cli.CliFramework;
using UnityUse.Cli.Services;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

namespace UnityUse.Cli.Commands;

/// <summary>
/// pair command - Pair with Unity Editor and save configuration
/// </summary>
public class PairCommand : UnityCommandBase
{
    public PairCommand() : base(
        name: "pair",
        description: "Pair with Unity Editor",
        usage: "pair [project_path | pipe_name | host:port] [--include-lan] [--token <token>]",
        detailDescription: @"Pair with a Unity instance and save the connection to .unityuse/connection.

Target (optional positional) - accepted forms, tried in this order:
- host:port            remote Player direct connection
- full pipe name       e.g. unity_use_myproject_a1b2c3d4 (legacy form, still accepted
                       for old saved configs; scan no longer lists pipe names)
- project path         absolute or relative path of the Unity project root
                       (exact match, then path-suffix like 'Dev/MyGame' or just 'MyGame',
                       then substring; ~ is expanded)
- project name         bare name fallback ('MyGame' matches by folder/pipe basename;
                       ambiguous names error with the live instances listed)
Omitted: auto-pair — the only instance, or (with several live) the one whose project
root contains the current working directory; anything else lists all instances with
their project paths.

Auto-pairing is LOUD: it always announces which project (path) it paired with and how
to switch, so a wrong target is visible on the first command.

Flags:
- include-lan: include LAN Players in the scan (boolean, =true/=false/=1/=0).
  Both ends must opt in: the Player needs UnityUseRuntimeServer's Enable Lan Discovery
  checked (off by default). Without the flag the scan is local-pipes-only.
- token: pairing token for a token-protected remote Player (the token set on its
  UnityUseRuntimeServer component). Stored in .unityuse/connection; only a one-time
  proof ever goes on the wire (challenge-response, plaintext never transmitted).

The .unityuse config dir follows the process CWD: when pair CREATES it, a note with
the full directory path is printed (stderr in --json mode) - verify that path is your
intended working root, and keep .unityuse/ out of version control (.gitignore).
Stored configs self-heal: if the paired pipe is renamed (package upgrade) but the same
project root is live, the connection is re-pointed automatically (announced on stderr).

Examples:
  pair                            - Auto-pair, or list instances with project paths
  pair /Users/me/Dev/MyGame       - Pair by project path (also 'Dev/MyGame' or 'MyGame')
  pair unity_use_mygame_a1b2c3d4  - Pair by full pipe name (legacy; use project paths)
  pair 192.168.1.50:62211 --token X - Pair a token-protected remote Player
  pair --include-lan              - Scan local + LAN Players (UDP probe)",
        validator: args => true,
        action: ExecutePair)
    { }

    private static void ExecutePair(string[] args)
    {
        var knownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--include-lan",
            "--token"
        };
        var boolFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "--include-lan"
        };

        var flags = ParseFlags(args, knownFlags, boolFlags, out var positionals);
        if (flags == null) return;

        var targetArg = positionals.Count > 0 ? positionals[0] : null;
        var includeLan = GetBoolFlag(flags, "--include-lan");
        var token = GetFlag(flags, "--token");
        ExecuteAsync(targetArg, includeLan, token).Wait();
    }

    /// <summary>
    /// 打印连接信息 + 项目 addon 摘要（与 MCP pair 返回内容一致）。
    /// addon 列表由 Unity 端在 ping(include_addons=true) 响应中附带；Runtime Player 无 addon。
    /// </summary>
    private static void PrintConnectionInfo(ConnectResult result)
    {
        // --json 模式:标准信封(与所有 Unity 命令一致,此前 pair 把人类文本打进 stdout
        // 破坏"stdout 恒为单个可解析 JSON"契约——pair/scan 绕过 JSON 管线是审计遗留 P1)
        if (CliOptions.JsonMode)
        {
            WriteJson(new
            {
                id = (string?)null,
                success = true,
                result
            });
            return;
        }

        Console.WriteLine(result.IsEditor
            ? $"Paired with Unity project: {result.ProjectName}"
            : $"Paired with remote Player: {result.ProjectName}");
        if (!string.IsNullOrEmpty(result.ProjectPath))
            Console.WriteLine($"Project path: {result.ProjectPath}");
        if (!string.IsNullOrEmpty(result.UnityVersion))
            Console.WriteLine($"Unity version: {result.UnityVersion}");
        if (!string.IsNullOrEmpty(result.RenderPipeline))
            Console.WriteLine($"Render pipeline: {result.RenderPipeline}");
        if (!string.IsNullOrEmpty(result.CurrentScene))
            Console.WriteLine($"Current scene: {result.CurrentScene}");
        if (result.IsPlaying)
            Console.WriteLine("Play mode: Playing");
        // runInBackground=false 时 Play Mode 失焦会暂停播放循环——后台采样/自动化前必须知道。
        // BackgroundRunManager 同时设置前台 Interaction Mode 与 Play 的 runInBackground；
        // 前者只取消前台空闲等待，不能解除失焦 EditMode 的降频。裸设 runInBackground
        // 进 Play 时会被 PlayerSettings 重置。
        if (!result.RunInBackground)
            Console.WriteLine("Run in background: DISABLED - play mode pauses when the editor window loses focus " +
                "(enable durably: execute_code \"UnityUse.Editor.BackgroundRunManager.SetEnabled(true);\")");
        // No Throttling 只影响前台 Editor/USL tick；失焦 EditMode 在所有模式下都会降频。
        if (result.IsEditor && !string.IsNullOrEmpty(result.EditorInteractionMode) &&
            result.EditorInteractionMode != "no_throttling")
            Console.WriteLine($"Editor interaction mode: {result.EditorInteractionMode} (foreground-throttled) - " +
                              "No Throttling only removes foreground idle waits; unfocused EditMode remains throttled in every mode " +
                              "(Control Panel: 'Allow background run')");
        // 包导入形态:junction/符号链接 = 实时联动源码仓库(变更扫描偶发漏文件,源码改动需强制重导入验证)
        if (result.IsEditor && result.PackageIsLink == true)
            Console.WriteLine($"Package import: {result.PackagePath} (junction/symlink - live-linked to the source repo; " +
                              "source edits need a forced reimport to be picked up reliably)");
        else if (result.IsEditor && result.PackageIsLink == false && !string.IsNullOrEmpty(result.PackagePath))
            Console.WriteLine($"Package import: {result.PackagePath} (regular copy - source repo edits do NOT reach this editor)");

        // addon 摘要：由 Unity 端扫描 Assets/+Packages/ 返回（与 MCP pair 返回的 Addons 内容一致）
        if (result.Addons != null && result.Addons.Count > 0)
        {
            Console.WriteLine($"\nAddons ({result.Addons.Count}): prefer reusing these via execute_script before writing a new script.");
            foreach (var a in result.Addons)
            {
                var cat = !string.IsNullOrEmpty(a.Category) ? $"[{a.Category}] " : "";
                var desc = !string.IsNullOrEmpty(a.Description) ? $" - {a.Description}" : "";
                Console.WriteLine($"  {cat}{a.Name}{desc}");
            }
            Console.WriteLine("(run 'list_addons' for parameters and paths)");
        }
    }

    private static async Task ExecuteAsync(string? arg, bool includeLan, string? token)
    {
        using var connection = new ConnectionManager();

        // host:port 语法探测不需要扫描，直接连（此前的显式 TCP 分支漏存 Host/Port 导致
        // IsTcp=false——统一由 PairingPolicy 拆分并完整落盘）
        if (arg != null && PairingPolicy.TrySplitHostPort(arg, out var host, out var port))
        {
            var direct = await connection.ConnectTcpAsync(host, port, includeAddons: true, token: token);
            if (direct.Success)
            {
                ReportConfigDirCreated(ConfigManager.SaveConnection(new ConnectionConfig
                {
                    Name = arg, Host = host, Port = port, Token = token, ProjectPath = direct.ProjectPath
                }));
                PrintConnectionInfo(direct);
                return;
            }
            WriteError($"Pairing failed: {direct.Error}", "connection");
            return;
        }

        // 其余形态（无参/管道名/工程路径/项目名）：富化扫描 → 统一解析
        var probed = await connection.ScanPipesEnrichedAsync(null, includeLan: includeLan);
        var target = PairingPolicy.Resolve(arg, probed, Environment.CurrentDirectory);

        switch (target.Kind)
        {
            case PairTargetKind.None:
                // NU-190：分诊换词（编辑器在跑但管道零个 → 指路装包，不再误指"编辑器没开"）
                WriteError(UnityPresence.NoInstancesMessage(UnityPresence.IsUnityRunning()), "connection");
                return;
            case PairTargetKind.NotFound:
                WriteError($"No live instance matches '{arg}'. Live instance(s):\n{PairingPolicy.FormatCandidates(probed)}\n" +
                           "Accepted: full pipe name | project path (exact/suffix/basename) | host:port", "connection");
                return;
            case PairTargetKind.Ambiguous:
                // 多候选是"需要显式选择"的失败形态：列清单带工程路径。
                // type=connection（与自动配对路径统一，2026-10-28 拍板；exit 3）——
                // Retry 列注记：给出唯一目标后才可能成功
                WriteError(
                    $"{target.Candidates.Count} live instances match" +
                    (arg != null ? $" '{arg}'" : " (the working directory does not uniquely identify one)") +
                    $" — specify one: pair <project-path-or-pipe-name>\n{PairingPolicy.FormatCandidates(target.Candidates)}", "connection");
                return;
        }

        var pipe = target.Pipe!;
        // 响亮宣布：配到谁（路径）、为什么、还有几个别的目标——agent 打错目标当场能看见
        var why = target.Kind switch
        {
            PairTargetKind.CwdUnique => "matches the current working directory",
            PairTargetKind.ByPath => "matched by project path",
            PairTargetKind.ByName => "matched by project name",
            // NU-176：管道名精确命中（含 \\.\pipe\ 前缀写法与旧裸名剥哈希兜底）此前落进
            // 默认文案 "the only instance"——与同一行的 "N other instance(s) live" 自相矛盾
            PairTargetKind.ExactPipe => "matched by pipe name",
            _ => "the only instance", // Single；TcpExplicit 在此之前已直连返回
        };
        Console.Error.WriteLine(
            $"Pairing with: {pipe.ProjectName} ({pipe.ProjectPath ?? pipe.Name}) — {why}" +
            (probed.Count > 1 ? $" — {probed.Count - 1} other instance(s) live" : ""));

        if (pipe.IsRemote)
        {
            var tcpResult = await connection.ConnectTcpAsync(pipe.Host!, pipe.Port!.Value, includeAddons: true, token: token);
            if (tcpResult.Success)
            {
                ReportConfigDirCreated(ConfigManager.SaveConnection(new ConnectionConfig
                {
                    Name = $"{pipe.Host}:{pipe.Port}", Host = pipe.Host, Port = pipe.Port, Token = token,
                    ProjectPath = tcpResult.ProjectPath
                }));
                PrintConnectionInfo(tcpResult);
                return;
            }
            WriteError($"Pairing failed: {tcpResult.Error}", "connection");
            return;
        }

        var result = await connection.ConnectAsync(pipe.Name, includeAddons: true);
        if (result.Success)
        {
            ReportConfigDirCreated(ConfigManager.SaveConnection(new ConnectionConfig
            {
                Name = pipe.Name, Token = token, ProjectPath = result.ProjectPath
            }));
            PrintConnectionInfo(result);
        }
        else
        {
            WriteError($"Pairing failed: {result.Error}", "connection");
        }
    }
}
