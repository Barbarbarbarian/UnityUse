using System.Security.Cryptography;
using System.Text;

namespace UnityUse.Core.Services;

/// <summary>
/// 管道命名约定（2026-10-27 路径寻址批次）：
/// <c>unity_use_&lt;sanitized_basename&gt;_&lt;8hex&gt;</c>，8hex = 规范化工程完整路径的
/// SHA-256 前 8 位。同名工程并开时管道名唯一且确定（域重载/重启/认领顺序都不漂移），
/// 消灭了旧方案里第二个同名编辑器反复 "All pipe instances are busy" 的碰撞。
/// Unity 包侧生成器是 <c>Runtime/Communication/PipeNameHash.cs</c>（包不引用本库，
/// 算法与 Sanitize 规则两侧必须保持一致）。
/// </summary>
public static class PipeName
{
    public const string Prefix = "unity_use_";

    /// <summary>哈希输入的规范化：分隔符统一 '/'、去尾分隔符、小写不变文化——跨 OS/大小写稳定。</summary>
    public static string NormalizePath(string path) =>
        path.Replace('\\', '/').TrimEnd('/').ToLowerInvariant();

    /// <summary>规范化路径的 8 位小写 hex 哈希后缀（与包侧 PipeNameHash.Suffix 同算法）。</summary>
    public static string HashSuffix(string fullPath)
    {
        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(NormalizePath(fullPath)));
        var sb = new StringBuilder(8);
        for (var i = 0; i < 4; i++) sb.Append(bytes[i].ToString("x2"));
        return sb.ToString();
    }

    /// <summary>路径比较的字符串比较语义：大小写不敏感文件系统（Windows/macOS）忽略大小写，Linux 逐字符。</summary>
    public static StringComparison PathComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>管道名是否带 8 位 hex 哈希后缀（<c>_xxxxxxxx</c> 结尾且 x 全 hex）。
    /// 最短合法形 = ≥1 字符基名 + '_' + 8hex；对剥过前缀的裸基名同样成立。</summary>
    public static bool HasHashSuffix(string pipeName)
    {
        if (pipeName.Length < 10) return false;
        if (pipeName[^9] != '_') return false;
        for (var i = pipeName.Length - 8; i < pipeName.Length; i++)
        {
            if (!Uri.IsHexDigit(pipeName[i])) return false;
        }
        return true;
    }

    /// <summary>
    /// 剥掉哈希后缀（无后缀原样返回）。防御：恰好以 8 位 hex 结尾的普通项目名
    /// （如 <c>unity_use_deadbeef</c>）剥完只剩前缀——保留原样不剥。
    /// </summary>
    public static string StripHashSuffix(string pipeName)
    {
        if (!HasHashSuffix(pipeName)) return pipeName;
        var stripped = pipeName[..^9];
        // 剥完为空或只剩 "unity_use" = 项目名本身恰为 8 位 hex（如 unity_use_deadbeef），不是哈希后缀
        if (stripped.Length == 0 || stripped == Prefix[..^1]) return pipeName;
        return stripped;
    }

    /// <summary>剥掉可选的 <c>\\.\pipe\</c> / <c>/tmp/</c> 前缀、<c>unity_use_</c> 前缀与哈希后缀后的项目基名（显示/匹配用）。</summary>
    public static string BaseNameOf(string pipeName)
    {
        var name = pipeName;
        if (name.StartsWith(@"\\.\pipe\", StringComparison.Ordinal))
            name = name.Substring(@"\\.\pipe\".Length);
        else if (name.StartsWith("/tmp/", StringComparison.Ordinal))
            name = name.Substring("/tmp/".Length);
        if (name.StartsWith(Prefix, StringComparison.Ordinal))
            name = name.Substring(Prefix.Length);
        return StripHashSuffix(name);
    }

    /// <summary>
    /// 与包侧 SanitizeName / SanitizePipeName 同规则：字母数字与下划线保留、其余→'_'、小写。
    /// 两侧改动必须同步。
    /// </summary>
    public static string Sanitize(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
        return sb.ToString().ToLowerInvariant();
    }

    /// <summary>
    /// 工程根是否包含 cwd（相等或为其祖先；反向不算——站在含多个工程的父目录里不猜）。
    /// 两边先规范化（GetFullPath + 尽力解析符号链接，macOS /tmp→/private/tmp、junction）。
    /// </summary>
    public static bool PathContains(string projectPath, string cwd)
    {
        var p = NormalizeRealPath(projectPath);
        var c = NormalizeRealPath(cwd);
        if (p.Length == 0 || c.Length == 0) return string.Equals(p, c, PathComparison);
        if (string.Equals(p, c, PathComparison)) return true;
        // 段对齐前缀：/a/b ⊇ /a/b/c，而 /a/b ⊉ /a/bc
        return c.StartsWith(p + "/", PathComparison);
    }

    /// <summary>两条路径是否指同一位置（同 PathContains 的规范化与大小写语义）。</summary>
    public static bool SamePath(string a, string b) =>
        string.Equals(NormalizeRealPath(a), NormalizeRealPath(b), PathComparison);

    private static string NormalizeRealPath(string path)
    {
        // NU-203：逐级解析路径上每一级目录的链接（含叶子）。只解析叶子（旧行为）在祖先
        // 是链接时（macOS /var、/tmp 本身是符号链接）会让同一位置的两种拼法
        // （/var/... vs /private/var/...）判不相等——cwd 识别实例、保存配置自愈全部失效。
        // 分隔符要在走链接之前统一：比较形态 NormalizePath 本来就把两种分隔符看成同一种，
        // 但 POSIX 上 '\' 不是分隔符——不先换掉就切不出层级，另一种分隔符的拼法解析不到
        // 祖先链接，和它的原生拼法（解析到了）对不上。
        // 中途不可解析（不存在/权限/平台不支持）返回原路径，不劣于旧行为
        var full = Path.GetFullPath(WithPlatformSeparators(path));
        try { full = ResolveAncestorLinks(full, 0); }
        catch { /* 平台不支持：原样 */ }
        return NormalizePath(full);
    }

    /// <summary>把另一种分隔符换成平台分隔符，供路径解析用。首字符不动——POSIX 上开头的 '\'
    /// 不是根，换掉会把相对路径变成绝对路径。</summary>
    private static string WithPlatformSeparators(string path)
    {
        if (Path.DirectorySeparatorChar == '\\') return path; // Windows：GetFullPath 本来两种都认
        return path.Length > 1 ? path[0] + path.Substring(1).Replace('\\', '/') : path;
    }

    /// <summary>递归解析链接目标的层数兜底。</summary>
    private const int MaxLinkDepth = 40;

    /// <summary>逐级解析路径上每一级目录的链接（含叶子）。解析到存在深度为止——
    /// 首个不存在的级之后的段原样续接（未存在的路径无链接可解，但已解析的前缀仍然有效：
    /// pathContains 常见形态是"计划中的 cwd"，不能因目标尚不存在丢掉祖先解析）。
    /// 链接的目标路径自己再走一遍逐级解析：<see cref="Directory.ResolveLinkTarget(string, bool)"/>
    /// 只顺着"链接→链接"的链走，不解析目标路径里的祖先目录——macOS 上绝对链接的目标常写作
    /// /var/...，而 /var 本身是链接，直接采用它的 FullName 会把已解析的前缀换回未解析的拼法。</summary>
    private static string ResolveAncestorLinks(string full, int depth)
    {
        // 目标路径经由自身拼写的链接会无限递归（/p/A → /p/A/s）：按层数兜底
        if (depth > MaxLinkDepth) throw new IOException("too many levels of symbolic links");
        var root = Path.GetPathRoot(full)!;
        var segments = full.Substring(root.Length)
            .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        var stillResolving = true;
        foreach (var segment in segments)
        {
            var candidate = Path.Combine(current, segment);
            if (!stillResolving)
            {
                current = candidate;
                continue;
            }
            try
            {
                var target = Directory.ResolveLinkTarget(candidate, returnFinalTarget: true)?.FullName;
                // 不是链接（null）：本级原样续接；是链接：目标路径逐级解析到底再续接
                current = target == null ? candidate : ResolveAncestorLinks(target, depth + 1);
            }
            catch
            {
                // 不存在 / 不可解析：从这里起不再解析，段原样续接
                stillResolving = false;
                current = candidate;
            }
        }
        return current;
    }
}
