using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace UnityUse.Core.Services;

/// <summary>
/// 嵌入文档目录：编译时经 csproj 的 EmbeddedResource 嵌入 Docs/Embedded/ 下的文本文件，
/// 运行时按键读取。外部 .md 文件是唯一源——二进制里的内容是构建产物，禁止在代码里
/// 手写文档字符串再"同步"过来（那正是本机制要消灭的双源漂移）。
///
/// 键形如 "usl_ref/verbs"（对应 Docs/Embedded/usl_ref/verbs.md）。
/// 消费方：UnityMcpServer 的 script_ref / usl_ref / workflow 工具。
/// </summary>
public static class DocCatalog
{
    private static readonly Dictionary<string, string> Cache = new();
    private static readonly object Gate = new();
    private static bool _loaded;

    /// <summary>目录前缀 = 工具名（如 "usl_ref"）下的全部章节键，按文件名排序。</summary>
    public static IReadOnlyList<string> ListSections(string tool)
    {
        Load();
        var prefix = tool.TrimEnd('/') + "/";
        var keys = new List<string>();
        foreach (var key in Cache.Keys)
        {
            if (key.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase))
            {
                keys.Add(key[(prefix.Length)..]);
            }
        }
        keys.Sort(StringComparer.OrdinalIgnoreCase);
        return keys;
    }

    /// <summary>读取一章；不存在返回 null（调用方决定如何报错）。资源未命中时尝试磁盘回退。</summary>
    public static string? Get(string key)
    {
        Load();
        var k = Normalize(key);
        if (Cache.TryGetValue(k, out var content)) return content;
        // NU-178：磁盘回退只服务 catalog 的已知键。节名带 ".."/路径段时此前经 Path.Combine
        // 越过 Docs/Embedded 读到任意 markdown——结果随 exe 位置变（开发机命中仓库根、
        // 用户安装位置拒绝），不是有意的接口。未知键一律 null（= Unknown section 报错）
        if (Array.IndexOf(KnownKeys, k) < 0) return null;
        return ReadFromDisk(k);
    }

    /// <summary>
    /// 磁盘回退：嵌入资源缺失（single-file 边缘形态、开发期未重编译）时按固定相对路径读
    /// 仓库或发布包内的 Docs/Embedded/。找不到返回 null——调用方的 fallback 文案兜底。
    /// </summary>
    private static string? ReadFromDisk(string key)
    {
        try
        {
            var candidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "Docs", "Embedded"),
                Path.Combine(Environment.CurrentDirectory, "Docs", "Embedded"),
                // file-based 测试/开发态：bin/Debug/net10.0 → 仓库根
                Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Docs", "Embedded"),
            };
            foreach (var root in candidates)
            {
                var path = Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar) + ".md");
                if (File.Exists(path)) return File.ReadAllText(path);
            }
        }
        catch { /* 兜底路径不抛 */ }
        return null;
    }

    /// <summary>"usl_ref" + "verbs" → "usl_ref/verbs"。</summary>
    public static string? Get(string tool, string section)
        => Get($"{tool.TrimEnd('/')}/{section.TrimStart('/')}");

    private static string Normalize(string key)
        => key.Trim().Trim('/').Replace('\\', '/').ToLowerInvariant();

    /// <summary>
    /// 已知键清单（与 UnityUseCore.csproj 的 EmbeddedResource LogicalName 一一对应）。
    /// 不用 Assembly.GetManifestResourceNames 枚举：single-file bundle 下它返回空集
    /// （实测 2026-10），而按 LogicalName 精确取流可靠。清单漂移由防腐化测试
    /// tools/EmbeddedDocsCatalogTests.cs 拦截（断言磁盘文件集 == 本清单）。
    /// </summary>
    private static readonly string[] KnownKeys =
    {
        "usl_ref/overview", "usl_ref/reference", "usl_ref/examples",
        "script_ref/overview", "script_ref/builtin", "script_ref/safety", "script_ref/addon",
        "script_ref/csharp_diff",
        "workflow/overview",
    };

    private static void Load()
    {
        lock (Gate)
        {
            if (_loaded) return;

            var asm = Assembly.GetExecutingAssembly();
            foreach (var key in KnownKeys)
            {
                // LogicalName 规则：路径分隔变点、保留 .md 扩展
                var resourceName = "UnityUseCore.DocEmbedded." + key.Replace('/', '.') + ".md";
                try
                {
                    using var stream = asm.GetManifestResourceStream(resourceName);
                    if (stream == null) continue;
                    using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
                    Cache[key] = reader.ReadToEnd();
                }
                catch { /* 单键缺失不拖垮整个目录——磁盘回退兜底 */ }
            }

            _loaded = true;
        }
    }
}
