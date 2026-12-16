#:project ../UnityUseCore/UnityUseCore.csproj
// 防腐化测试（headless runner 同侪）：嵌入文档的 csproj 清单 == 磁盘目录。
// 放在 tools/ 下以源码形态供 review；接入 Unity 测试域需要 Unity 侧依赖，此处由 CI 的
// build job 编译执行——见 tools/EmbeddedDocsCatalogTests/README 说明。
// 简化落地：以 xUnit-free 的控制台断言实现，由 CI dotnet run 调用。
// 若后续 UnityUseCore 增加 .NET 测试工程，可迁移为正式测试类。

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityUse.Core.Services;

var root = Path.Combine(FindRepoRoot(), "Docs", "Embedded");
var disk = Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories)
    .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/'))
    .Where(p => p != "README.md")
    .OrderBy(p => p, StringComparer.Ordinal)
    .ToList();

// single-file bundle 下 GetManifestResourceNames 不可靠（返回空集，实测 2026-10），
// 因此正向校验用 DocCatalog 公开接口（KnownKeys 驱动）逐一比对内容；反向校验比对
// KnownKeys 清单与磁盘清单（csproj LogicalName 与 KnownKeys 由本测试的第三段钉死）。
var mismatches = 0;
foreach (var rel in disk)
{
    if (rel.EndsWith("README.md", StringComparison.OrdinalIgnoreCase)) continue;
    var key = rel[..^3]; // strip .md
    var viaCatalog = DocCatalog.Get(key);
    var diskText = File.ReadAllText(Path.Combine(root, rel));
    if (viaCatalog == null)
    {
        Console.WriteLine($"MISSING: {rel} not served (KnownKeys/manifest gap, or stale build)");
        mismatches++;
    }
    else if (viaCatalog != diskText)
    {
        Console.WriteLine($"CONTENT DRIFT: {rel} (assembly != disk — rebuild needed)");
        mismatches++;
    }
}

// 反向：DocCatalog 能服务、磁盘却没有的键（KnownKeys 多列了，或磁盘文件被删）
foreach (var tool in new[] { "usl_ref", "script_ref", "workflow" })
{
    foreach (var sec in DocCatalog.ListSections(tool))
    {
        var rel = $"{tool}/{sec}.md";
        if (!disk.Contains(rel))
        {
            Console.WriteLine($"STALE key: {rel} served but no disk file");
            mismatches++;
        }
    }
}

// NU-178：节名越界必须按 Unknown section 拒绝——磁盘回退只服务已知键，节名里的
// "../" 段此前经 Path.Combine 越过 Docs/Embedded 读到任意 markdown（结果随 exe
// 位置变）。TS 版 CLI 已按此行为实现（UnityUseTsCli/tests/moreTools.test.ts），此处锁 parity
var escapes = new[]
{
    ("script_ref", "../workflow/overview"),
    ("script_ref", "..\\usl_ref\\reference"),
    ("script_ref", "../../README"),
    ("workflow", ".."),
};
foreach (var (tool, section) in escapes)
{
    if (DocCatalog.Get(tool, section) != null)
    {
        Console.WriteLine($"ESCAPE: {tool} {section} reads outside the catalog (must be null)");
        mismatches++;
    }
}
// 合法键仍非空（门不能把正常服务挡掉）
foreach (var key in new[] { "script_ref/overview", "usl_ref/reference", "workflow/overview" })
{
    if (string.IsNullOrEmpty(DocCatalog.Get(key)))
    {
        Console.WriteLine($"REGRESSION: {key} must still serve content");
        mismatches++;
    }
}

Console.WriteLine(mismatches == 0
    ? $"OK: {disk.Count} embedded docs match disk exactly (" + string.Join(", ", disk) + ")"
    : $"FAIL: {mismatches} mismatches");
return mismatches == 0 ? 0 : 1;

static string FindRepoRoot()
{
    // file-based app 的 BaseDirectory 在 {repo}/tools/bin/Debug/net10.0 深处，
    // 向上回溯不一定经过仓库根——优先环境（CI 从仓库根调用），再回溯，再退当前目录
    var candidates = new[] { Environment.CurrentDirectory, AppContext.BaseDirectory };
    foreach (var start in candidates)
    {
        var dir = start;
        while (dir != null && !File.Exists(Path.Combine(dir, "mcp-unity.sln")))
            dir = Path.GetDirectoryName(dir);
        if (dir != null) return dir;
    }
    throw new InvalidOperationException("repo root not found (run from repo root or any subdir)");
}
