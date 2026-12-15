using System.IO;
using UnityUse.Core.Models;

namespace UnityUse.Core.Services;

/// <summary>pair 目标解析的决策种类（PairingPolicy.Resolve）。</summary>
public enum PairTargetKind
{
    /// <summary>没有任何实例</summary>
    None,
    /// <summary>唯一实例（本地/远程看 Pipe.IsRemote）</summary>
    Single,
    /// <summary>多实例但 cwd 包含判定唯一命中</summary>
    CwdUnique,
    /// <summary>参数精确命中枚举到的管道名（含 \\.\pipe\ 前缀写法）</summary>
    ExactPipe,
    /// <summary>参数是 host:port（TcpHost/TcpPort 已拆出）</summary>
    TcpExplicit,
    /// <summary>参数按工程路径命中（精确 &gt; 段对齐后缀 &gt; 子串，同层唯一才中）</summary>
    ByPath,
    /// <summary>参数按项目基名兜底命中（剥哈希管道基名 / 工程目录名）</summary>
    ByName,
    /// <summary>多候选（Candidates 带全部命中，调用方列清单让 agent 显式选择）</summary>
    Ambiguous,
    /// <summary>给了参数但什么都匹配不上</summary>
    NotFound,
}

/// <summary>pair 目标解析结果。Pipe 为选中实例（None/Ambiguous/NotFound/TcpExplicit 下为 null）。</summary>
public sealed class PairTarget
{
    public PairTargetKind Kind { get; init; }
    public PipeInfo? Pipe { get; init; }
    /// <summary>参与本次决策的全部实例（None/NotFound 下为入参原样或空）——错误清单的原料。</summary>
    public List<PipeInfo> Candidates { get; init; } = new();
    public string? TcpHost { get; init; }
    public int? TcpPort { get; init; }
}

/// <summary>
/// 配对目标解析（2026-10-27 路径寻址）：CLI 无参 pair、CLI 每命令自动连接、MCP 自动扫描、
/// MCP/CLI pair 显式参数共用这一份决策。入参 probed 必须来自富化扫描
/// （ConnectionManager.ScanPipesEnrichedAsync）——路径解析与 cwd 消歧依赖 ProjectPath。
/// 纯函数无 IO，决策表由 tools/ConnectionLogicTests.cs 钉死。
/// </summary>
public static class PairingPolicy
{
    /// <summary>
    /// 解析配对目标。arg 语义按顺序尝试：host:port 语法 → 精确管道名 → 工程路径
    /// （精确/段对齐后缀/子串；裸名不做子串以免误中路径里恰好含该词的工程）→
    /// 项目基名兜底（剥哈希管道基名 / 工程目录名）。arg 为 null 走自动策略：
    /// 0 实例 None；1 实例 Single；多实例时唯一 PathContains(projectPath, cwd) 命中
    /// 则 CwdUnique，否则 Ambiguous。
    /// </summary>
    public static PairTarget Resolve(string? arg, IReadOnlyList<PipeInfo> probed, string? cwd)
    {
        if (probed.Count == 0)
            return new PairTarget { Kind = PairTargetKind.None };

        if (arg != null)
            return ResolveExplicit(arg, probed);

        if (probed.Count == 1)
            return new PairTarget { Kind = PairTargetKind.Single, Pipe = probed[0], Candidates = ToList(probed) };

        if (cwd != null)
        {
            var hits = probed
                .Where(p => p.ProjectPath != null && PipeName.PathContains(p.ProjectPath, cwd))
                .ToList();
            if (hits.Count == 1)
                return new PairTarget { Kind = PairTargetKind.CwdUnique, Pipe = hits[0], Candidates = ToList(probed) };
        }

        return new PairTarget { Kind = PairTargetKind.Ambiguous, Candidates = ToList(probed) };
    }

    private static PairTarget ResolveExplicit(string arg, IReadOnlyList<PipeInfo> probed)
    {
        // host:port 语法探测优先（Windows 盘符路径的 ':' 会被端口解析挡下）
        if (TrySplitHostPort(arg, out var host, out var port))
            return new PairTarget { Kind = PairTargetKind.TcpExplicit, TcpHost = host, TcpPort = port };

        // 精确管道名（容忍 \\.\pipe\ 前缀写法）
        var exact = probed.Where(p => p.Name == arg || @"\\.\pipe\" + p.Name == arg).ToList();
        if (exact.Count == 1)
            return new PairTarget { Kind = PairTargetKind.ExactPipe, Pipe = exact[0], Candidates = ToList(probed) };
        if (exact.Count > 1)
            return new PairTarget { Kind = PairTargetKind.Ambiguous, Candidates = ToList(probed) };
        // C②（2026-10-28）：哈希后缀启用前的旧裸名（"unity_use_mygame"——2026-10 前
        // 它就是真实管道名）按剥哈希等值兜底。唯一命中才中；两个不同路径 sanitize 出
        // 同名基数的极端场景交给歧义报错。
        var legacyBare = probed.Where(p => PipeName.StripHashSuffix(p.Name) == arg).ToList();
        if (legacyBare.Count == 1)
            return new PairTarget { Kind = PairTargetKind.ExactPipe, Pipe = legacyBare[0], Candidates = ToList(probed) };
        if (legacyBare.Count > 1)
            return new PairTarget { Kind = PairTargetKind.Ambiguous, Candidates = ToList(probed) };

        var byPath = MatchByPath(arg, probed);
        if (byPath != null) return byPath;

        var byName = MatchByName(arg, probed);
        if (byName != null) return byName;

        return new PairTarget { Kind = PairTargetKind.NotFound, Candidates = ToList(probed) };
    }

    /// <summary>工程路径匹配：精确 = 3 &gt; 段对齐后缀 = 2 &gt; 子串 = 1（仅"像路径"的参数允许子串）。取最强层，层内唯一才中。
    /// 相对参数（如 <c>Dev/MyGame</c>）不锚定 cwd——它们语义上就是"路径尾部"，直接按规范化形态参与后缀匹配。</summary>
    private static PairTarget? MatchByPath(string arg, IReadOnlyList<PipeInfo> probed)
    {
        var expanded = ExpandUserPath(arg);
        // 子串层只对含分隔符/根的参数开放：裸名走基名匹配，否则 "MyGame" 会误中 /x/MyGame2
        var allowSubstring = arg.Contains('/') || arg.Contains('\\') || Path.IsPathRooted(arg);
        var rooted = Path.IsPathRooted(expanded);
        var target = rooted
            ? PipeName.NormalizePath(Path.GetFullPath(expanded))
            : PipeName.NormalizePath(expanded);

        // NU-163：POSIX 驱动器形式（Git Bash /c/...、WSL /mnt/c/...）的第二解释，与原解释
        // 并列参与 tier 匹配——无 MSYS 转换层的入口（MCP/DSH 的 JSON 参数通道）生成的这种
        // 路径在 Path.GetFullPath 下解析为 <当前盘>:\c\...，逐层失配 → NotFound 白耗一轮。
        // 只有真实命中 live pipe 才配对（唯一命中/歧义机制复用，不引入误配）
        string? posixTarget = null;
        if (TryPosixDrivePath(expanded, out var drivePath))
            posixTarget = PipeName.NormalizePath(Path.GetFullPath(drivePath));

        var bestTier = 0;
        List<PipeInfo>? hits = null;
        foreach (var p in probed)
        {
            if (p.ProjectPath == null) continue;
            var pp = PipeName.NormalizePath(Path.GetFullPath(p.ProjectPath));
            var tier = PathTier(pp, target, allowSubstring);
            if (posixTarget != null)
                tier = Math.Max(tier, PathTier(pp, posixTarget, allowSubstring));
            if (tier == 0) continue;
            if (tier > bestTier)
            {
                bestTier = tier;
                hits = [p];
            }
            else if (tier == bestTier)
            {
                hits ??= [];
                hits.Add(p);
            }
        }

        return (hits?.Count ?? 0) switch
        {
            1 => new PairTarget { Kind = PairTargetKind.ByPath, Pipe = hits![0], Candidates = ToList(probed) },
            0 => null,
            _ => new PairTarget { Kind = PairTargetKind.Ambiguous, Candidates = ToList(probed) },
        };
    }

    /// <summary>单解释的三档打分：精确 = 3 &gt; 段对齐后缀 = 2 &gt; 子串（开放时）= 1 &gt; 无 = 0。</summary>
    private static int PathTier(string normalizedProjectPath, string target, bool allowSubstring) =>
        string.Equals(normalizedProjectPath, target, PipeName.PathComparison) ? 3 :
        normalizedProjectPath.EndsWith("/" + target, PipeName.PathComparison) ? 2 :
        allowSubstring && normalizedProjectPath.Contains(target, PipeName.PathComparison) ? 1 : 0;

    /// <summary>
    /// POSIX 驱动器形式归一化（NU-163）：Git Bash 的 <c>/c/Users/...</c> 与 WSL 的
    /// <c>/mnt/c/Users/...</c> → <c>C:\Users\...</c>。仅单字母盘符形态转换，其余
    /// （/usr/local、/mnt/usb 等非盘符首段）不认。纯字符串映射，不验证盘符是否存在——
    /// 转换后仍走既有 tier 匹配，无 live pipe 命中自然 NotFound。
    /// </summary>
    public static bool TryPosixDrivePath(string path, out string windowsPath)
    {
        windowsPath = path;
        if (string.IsNullOrEmpty(path) || path[0] != '/') return false;

        // /mnt/<盘>/...（WSL 挂载风格）
        if (path.Length > 6 &&
            path.StartsWith("/mnt/", StringComparison.OrdinalIgnoreCase) &&
            char.IsAsciiLetter(path[5]) && path[6] == '/')
        {
            windowsPath = char.ToUpperInvariant(path[5]) + ":\\" + path[7..];
            return true;
        }

        // /<盘>/...（Git Bash / MSYS 风格）
        if (path.Length > 2 && char.IsAsciiLetter(path[1]) && path[2] == '/')
        {
            windowsPath = char.ToUpperInvariant(path[1]) + ":\\" + path[3..];
            return true;
        }
        return false;
    }

    /// <summary>按名兜底：剥哈希管道基名 == sanitize(arg)，或工程目录名 == arg（大小写不敏感）。唯一才中。</summary>
    private static PairTarget? MatchByName(string arg, IReadOnlyList<PipeInfo> probed)
    {
        var sanitized = PipeName.Sanitize(arg);
        var hits = probed.Where(p =>
            string.Equals(PipeName.BaseNameOf(p.Name), sanitized, StringComparison.OrdinalIgnoreCase) ||
            (p.ProjectPath != null &&
             string.Equals(PipeName.Sanitize(Path.GetFileName(p.ProjectPath.TrimEnd('/', '\\'))), sanitized,
                 StringComparison.OrdinalIgnoreCase))).ToList();
        return hits.Count switch
        {
            1 => new PairTarget { Kind = PairTargetKind.ByName, Pipe = hits[0], Candidates = ToList(probed) },
            0 => null,
            _ => new PairTarget { Kind = PairTargetKind.Ambiguous, Candidates = ToList(probed) },
        };
    }

    /// <summary>~ 与 ~/ 前缀展开到用户主目录（GetFullPath 不做这件事，而 shell 形态的参数很常见）。</summary>
    public static string ExpandUserPath(string path)
    {
        if (path == "~")
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (path.StartsWith("~/") || path.StartsWith("~\\"))
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[2..]);
        return path;
    }

    /// <summary>host:port 语法解析（IPv6 写法不在范围内，与既有 pair 行为一致）。</summary>
    public static bool TrySplitHostPort(string arg, out string host, out int port)
    {
        host = "";
        port = 0;
        var parts = arg.Split(':');
        if (parts.Length == 2 &&
            !string.IsNullOrWhiteSpace(parts[0]) &&
            int.TryParse(parts[1], out port) &&
            port is > 0 and <= 65535)
        {
            host = parts[0];
            return true;
        }
        return false;
    }

    /// <summary>
    /// 配置自愈（2026-10-27 哈希改名迁移）：配置的管道名已从枚举里消失时，尝试把配置
    /// 迁移到同一个工程的现名上。按存储 project_path 精确匹配（最可信）；旧配置无
    /// project_path 时退化按剥哈希基名匹配。唯一命中才迁移，返回更新后的配置；
    /// 名字还在 / TCP 配置 / 零或多命中一律返回 null（宁可报错列清单，绝不猜）。
    /// </summary>
    public static ConnectionConfig? ReresolveConfig(ConnectionConfig config, IReadOnlyList<PipeInfo> probed)
    {
        if (config.IsTcp || string.IsNullOrEmpty(config.Name)) return null;
        if (probed.Any(p => p.Name == config.Name)) return null; // 名字还在，无需自愈

        if (!string.IsNullOrEmpty(config.ProjectPath))
        {
            // 显式路径对不上：多半工程真关了/移动了，宁可报错也不按名猜
            var byPath = probed.Where(p => p.ProjectPath != null && PipeName.SamePath(p.ProjectPath, config.ProjectPath)).ToList();
            return byPath.Count == 1 ? Adopted(config, byPath[0]) : null;
        }

        var baseName = PipeName.Sanitize(PipeName.BaseNameOf(config.Name));
        var byName = probed
            .Where(p => string.Equals(PipeName.BaseNameOf(p.Name), baseName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return byName.Count == 1 ? Adopted(config, byName[0]) : null;
    }

    private static ConnectionConfig Adopted(ConnectionConfig config, PipeInfo pipe) => new()
    {
        Name = pipe.Name,
        Host = pipe.Host,
        Port = pipe.Port,
        Token = config.Token,
        ProjectPath = pipe.ProjectPath ?? config.ProjectPath,
    };

    /// <summary>实例清单的统一格式（CLI/MCP 错误消息共用）：基名 + 工程路径 + 远程端点 + 存活状态。</summary>
    public static string FormatCandidates(IReadOnlyList<PipeInfo> instances) =>
        string.Join("\n", instances.Select((p, i) =>
            $"  {i + 1}. {p.ProjectName}" +
            (p.ProjectPath != null ? $"  {p.ProjectPath}" : "") +
            (p.IsRemote ? $"  ({p.Host}:{p.Port})" : "") +
            (p.Responding == false ? "  [not responding]" : "")));

    private static List<PipeInfo> ToList(IReadOnlyList<PipeInfo> probed) => probed.ToList();
}
