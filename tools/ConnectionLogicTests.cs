#:project ../UnityUseCore/UnityUseCore.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
// 连接层决策逻辑测试（EmbeddedDocsCatalogTests 同侪）：PipeName 命名约定、
// PairingPolicy 全决策表、ConnectionConfig 自愈/round-trip。xUnit-free 控制台断言，
// CI build job `dotnet run tools/ConnectionLogicTests.cs` 执行；若后续出现正式
// .NET 测试工程可迁移。纯逻辑无真实管道——所有 PipeInfo 都是手工构造的。
// （#:property：文件式应用默认禁用反射序列化，ConfigManager 的 round-trip 段需要它，
//   与 UnityUseCore.csproj 里的同名属性保持一致。）

using System;
using System.Collections.Generic;
using System.IO;
using UnityUse.Core.Models;
using UnityUse.Core.Services;

var failures = 0;
var checks = 0;

void Check(bool cond, string name)
{
    checks++;
    if (!cond)
    {
        failures++;
        Console.WriteLine($"FAIL: {name}");
    }
}

PipeInfo Pipe(string name, string? path = null) =>
    new() { Name = name, ProjectName = PipeName.BaseNameOf(name), ProjectPath = path };

// ── 1. PipeName.HashSuffix：确定性 + 规范化 ──
var h1 = PipeName.HashSuffix("/Users/z/Dev/MyGame");
Check(h1.Length == 8, $"HashSuffix 长度 8（实际 {h1.Length}）");
Check(h1 == PipeName.HashSuffix("/Users/z/Dev/MyGame"), "HashSuffix 确定性");
Check(h1 == PipeName.HashSuffix("/Users/z/Dev/MyGame/"), "HashSuffix 忽略尾分隔符");
Check(h1 == PipeName.HashSuffix("\\Users\\z\\Dev\\MyGame"), "HashSuffix 忽略分隔符差异");
Check(h1 == PipeName.HashSuffix("/Users/Z/DEV/mygame"), "HashSuffix 大小写不敏感");
Check(h1 != PipeName.HashSuffix("/Users/z/Dev/MyGame2"), "HashSuffix 区分不同路径");
Check(System.Text.RegularExpressions.Regex.IsMatch(h1, "^[0-9a-f]{8}$"), "HashSuffix 全小写 hex");
// 与 .NET SHA256 参考实现对拍
{
    using var sha = System.Security.Cryptography.SHA256.Create();
    var expect = Convert.ToHexString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("/users/z/dev/mygame"))).ToLowerInvariant();
    Check(h1 == expect[..8], "HashSuffix 与参考 SHA256 一致");
}

// ── 2. HasHashSuffix / StripHashSuffix / BaseNameOf ──
Check(PipeName.HasHashSuffix($"unity_use_mygame_{h1}"), "HasHashSuffix 识别哈希名");
Check(!PipeName.HasHashSuffix("unity_use_mygame"), "HasHashSuffix 不误报裸名");
Check(!PipeName.HasHashSuffix("unity_use_abc"), "HasHashSuffix 短名不误报");
Check(!PipeName.HasHashSuffix("unity_use_mygame_1234567"), "HasHashSuffix 7 位 hex 不算");
Check(!PipeName.HasHashSuffix("unity_use_mygame_123456789"), "HasHashSuffix 9 位不算");
Check(!PipeName.HasHashSuffix("unity_use_mygame_1234567g"), "HasHashSuffix 非 hex 不算");
// 恰好 8 位 hex 结尾的项目名：剥完只剩前缀 → 保留原样（display 防御）
Check(PipeName.StripHashSuffix("unity_use_deadbeef") == "unity_use_deadbeef", "恰好 8 hex 的项目名不剥");
Check(PipeName.StripHashSuffix("unity_use_test1234") == "unity_use_test1234", "混合尾缀不误剥");
Check(PipeName.StripHashSuffix($"unity_use_mygame_{h1}") == "unity_use_mygame", "StripHashSuffix 剥哈希");
Check(PipeName.BaseNameOf(@"\\.\pipe\unity_use_mygame_ab12cd34") == "mygame", "BaseNameOf 剥 Windows 前缀+哈希");
Check(PipeName.BaseNameOf("/tmp/unity_use_mygame_ab12cd34") == "mygame", "BaseNameOf 剥 /tmp 前缀+哈希");
Check(PipeName.BaseNameOf("unity_use_mygame") == "mygame", "BaseNameOf 兼容旧裸名");
Check(PipeName.BaseNameOf("unity_use_runtime_myapp") == "runtime_myapp", "BaseNameOf 运行时名（无哈希）");
Check(PipeName.BaseNameOf("unity_use_runtime_myapp_ab12cd34") == "runtime_myapp", "BaseNameOf 运行时名（哈希）");

// ── 3. Sanitize 与包侧 SanitizeName 同规则 ──
Check(PipeName.Sanitize("My Game!") == "my_game_", "Sanitize 空格/标点→下划线+小写");
Check(PipeName.Sanitize("我的游戏") == "我的游戏", "Sanitize 保留非 ASCII 字母");

// ── 4. PathContains：方向与段对齐 ──
Check(PipeName.PathContains("/a/b", "/a/b"), "PathContains 相等");
Check(PipeName.PathContains("/a/b", "/a/b/c"), "PathContains 祖先");
Check(PipeName.PathContains("/a/b", "/a/b/c/d/e"), "PathContains 深层后代");
Check(!PipeName.PathContains("/a/b/c", "/a/b"), "PathContains 反向不算（cwd 是祖先）");
Check(!PipeName.PathContains("/a/b", "/a/bc"), "PathContains 段对齐（/a/b ⊉ /a/bc）");
Check(!PipeName.PathContains("/a/b", "/a2/b"), "PathContains 兄弟目录不算");
Check(!PipeName.PathContains("/a/b", "/x/y"), "PathContains 无关目录不算");
Check(PipeName.PathContains("/a/b/", "/a/b/c/"), "PathContains 尾分隔符归一");

// ── NU-203：祖先链接也要解析（macOS /var、/tmp 的同构验证；不可创建符号链接的环境跳过）──
var nu203Real = Path.Combine(Path.GetTempPath(), "nu203-real-" + Guid.NewGuid().ToString("N")[..8]);
var nu203Link = nu203Real + "-link";
try
{
    Directory.CreateDirectory(Path.Combine(nu203Real, "proj"));
    Directory.CreateSymbolicLink(nu203Link, nu203Real);
    var throughLink = Path.Combine(nu203Link, "proj");
    var direct = Path.Combine(nu203Real, "proj");
    Check(PipeName.SamePath(direct, throughLink), "SamePath 穿过祖先链接");
    Check(PipeName.PathContains(direct, Path.Combine(throughLink, "sub")), "PathContains 祖先链接为祖先");
}
catch (Exception) { Console.WriteLine("SKIP: NU-203 ancestor-link check (symlink creation unsupported here)"); }
finally
{
    try { if (Directory.Exists(nu203Link)) Directory.Delete(nu203Link); } catch { }
    try { if (Directory.Exists(nu203Real)) Directory.Delete(nu203Real, true); } catch { }
}

// ── NU-203 续：链接的目标路径自己也经由链接拼写（macOS 上任何以 /var/…、/tmp/… 拼写的绝对链接都是这个
//    形状）也要解析到底。任意平台构造同一形状：祖先链接下的目录，再给它建一个目标经由祖先链接拼写的链接。
//    另一种分隔符的拼法同样要走链接（POSIX 上 '\' 不是分隔符，先统一才切得出层级，否则只有原生拼法解析到
//    祖先链接、两种拼法对不上）──
var nu203bRoot = Path.Combine(Path.GetTempPath(), "nu203b-real-" + Guid.NewGuid().ToString("N")[..8]);
var nu203bLink = nu203bRoot + "-link";                 // 祖先链接 → nu203bRoot
var nu203bDirect = Path.Combine(nu203bRoot, "proj");
var nu203bVia = Path.Combine(nu203bLink, "proj");      // 经由祖先链接的拼法
var nu203bLeafLink = nu203bVia + "-link";              // 叶子链接，目标 = 经由祖先链接的拼法
var nu203OtherSep = Path.DirectorySeparatorChar == '\\' ? '/' : '\\';
// 另一种分隔符的拼法；首字符不动（POSIX 上开头的 '\' 不是根）
string Spelled(string p) => Path.DirectorySeparatorChar == '\\'
    ? p.Replace('\\', nu203OtherSep)
    : p[0] + p.Substring(1).Replace('/', nu203OtherSep);
try
{
    Directory.CreateDirectory(nu203bDirect);
    Directory.CreateSymbolicLink(nu203bLink, nu203bRoot);
    Directory.CreateSymbolicLink(nu203bLeafLink, nu203bVia);
    Check(PipeName.SamePath(nu203bDirect, nu203bLeafLink), "SamePath 链接目标经由祖先链接拼写");
    Check(PipeName.SamePath(nu203bVia, nu203bLeafLink), "SamePath 两侧都经由链接");
    Check(PipeName.PathContains(nu203bDirect, Path.Combine(nu203bLeafLink, "sub")), "PathContains 链接目标经由祖先链接拼写");
    Check(PipeName.SamePath(Spelled(nu203bVia), nu203bDirect), "SamePath 另一种分隔符拼法穿过祖先链接");
    Check(PipeName.PathContains(nu203bDirect, Spelled(Path.Combine(nu203bVia, "sub"))), "PathContains 另一种分隔符拼法 + 未存在的尾巴");
    Check(PipeName.PathContains(Spelled(nu203bDirect), Path.Combine(nu203bLeafLink, "sub")), "PathContains 另一种分隔符拼法为祖先 + 链接为后代");
}
catch (Exception) { Console.WriteLine("SKIP: NU-203 follow-up checks (symlink creation unsupported here)"); }
finally
{
    try { if (Directory.Exists(nu203bLeafLink)) Directory.Delete(nu203bLeafLink); } catch { }
    try { if (Directory.Exists(nu203bLink)) Directory.Delete(nu203bLink); } catch { }
    try { if (Directory.Exists(nu203bRoot)) Directory.Delete(nu203bRoot, true); } catch { }
}

// ── 5. PairingPolicy.Resolve：host:port / 精确管道名 ──
var probed2 = new List<PipeInfo>
{
    new() { Name = "unity_use_mygame_ab12cd34", ProjectName = "mygame", ProjectPath = "/Users/z/Dev/MyGame" },
    new() { Name = "unity_use_biomed_ef987612", ProjectName = "biomed", ProjectPath = "/Users/z/Dev/BioMed" },
};
var t = PairingPolicy.Resolve("192.168.1.50:62211", probed2, null);
Check(t.Kind == PairTargetKind.TcpExplicit && t.TcpHost == "192.168.1.50" && t.TcpPort == 62211, "host:port 语法探测");
Check(PairingPolicy.Resolve("C:\\Dev", probed2, null).Kind != PairTargetKind.TcpExplicit, "Windows 盘符路径不当 host:port");
Check(PairingPolicy.Resolve("h:p", probed2, null).Kind == PairTargetKind.NotFound, "非数字端口不算 host:port");
t = PairingPolicy.Resolve("unity_use_mygame_ab12cd34", probed2, null);
Check(t.Kind == PairTargetKind.ExactPipe && t.Pipe!.Name == "unity_use_mygame_ab12cd34", "精确管道名");
t = PairingPolicy.Resolve(@"\\.\pipe\unity_use_mygame_ab12cd34", probed2, null);
Check(t.Kind == PairTargetKind.ExactPipe, "精确管道名（\\\\.\\pipe\\ 前缀写法）");
// C②（2026-10-28）：哈希前时代的旧裸名 = 剥哈希等值兜底，唯一命中按 ExactPipe
t = PairingPolicy.Resolve("unity_use_mygame", probed2, null);
Check(t.Kind == PairTargetKind.ExactPipe && t.Pipe!.Name == "unity_use_mygame_ab12cd34", "旧裸管道名剥哈希兜底");
var sameBase = new List<PipeInfo>
{
    new() { Name = "unity_use_my_game_ab12cd34", ProjectName = "my_game", ProjectPath = "/x/MyGame" },
    new() { Name = "unity_use_my_game_99887766", ProjectName = "my_game2", ProjectPath = "/y/my_game" },
};
t = PairingPolicy.Resolve("unity_use_my_game", sameBase, null);
Check(t.Kind == PairTargetKind.Ambiguous, "旧裸名剥哈希多命中 → Ambiguous（不猜）");

// ── 6. PairingPolicy.Resolve：路径匹配三档 ──
t = PairingPolicy.Resolve("/Users/z/Dev/MyGame", probed2, null);
Check(t.Kind == PairTargetKind.ByPath && t.Pipe!.ProjectName == "mygame", "路径精确匹配");
t = PairingPolicy.Resolve("Dev/MyGame", probed2, null);
Check(t.Kind == PairTargetKind.ByPath && t.Pipe!.ProjectName == "mygame", "路径段对齐后缀匹配");
t = PairingPolicy.Resolve("mygame", probed2, null);
// 裸名作为路径尾命中（ByPath 后缀档）或基名兜底（ByName）都对，目标一致即可
Check((t.Kind == PairTargetKind.ByPath || t.Kind == PairTargetKind.ByName) && t.Pipe!.ProjectName == "mygame",
    "裸名命中正确工程（路径后缀档或基名兜底）");
var tricky = new List<PipeInfo>
{
    new() { Name = "unity_use_mygame2_11aabbcc", ProjectName = "mygame2", ProjectPath = "/Users/z/Dev/MyGame2" },
};
t = PairingPolicy.Resolve("mygame", tricky, null);
Check(t.Kind == PairTargetKind.NotFound, "裸名不做路径子串（不误中 MyGame2）");
t = PairingPolicy.Resolve("/Users/z/Dev/MyGame2", probed2, null);
Check(t.Kind == PairTargetKind.NotFound, "精确路径无命中 → NotFound");
t = PairingPolicy.Resolve("~/MyGame", new List<PipeInfo>
{
    new() { Name = "unity_use_mygame_ab12cd34", ProjectName = "mygame", ProjectPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "/MyGame" },
}, null);
Check(t.Kind == PairTargetKind.ByPath, "~ 展开后命中");
t = PairingPolicy.Resolve("nomatch", probed2, null);
Check(t.Kind == PairTargetKind.NotFound && t.Candidates.Count == 2, "全不中 → NotFound 带候选");

// ── 6b. NU-163：POSIX 驱动器形式（Git Bash /c/...、WSL /mnt/c/...）第二解释 ──
// 无 MSYS 转换层的入口（MCP/DSH JSON 参数通道）生成这种路径时，Path.GetFullPath 解析成
// <当前盘>:\c\... 逐层失配——第二解释与原解释并列参与既有 tier，只有真实命中才配对
var winProbed = new List<PipeInfo>
{
    new() { Name = "unity_use_mygame_ab12cd34", ProjectName = "mygame", ProjectPath = "C:\\Users\\z\\Dev\\MyGame" },
    new() { Name = "unity_use_biomed_ef987612", ProjectName = "biomed", ProjectPath = "D:\\Dev\\BioMed" },
};
Check(PairingPolicy.TryPosixDrivePath("/c/Users/z", out var win1) &&
      win1.Replace('/', '\\') == "C:\\Users\\z", "TryPosixDrivePath Git Bash 形式（剩余段分隔符归一后比对）");
Check(PairingPolicy.TryPosixDrivePath("/mnt/d/Game", out var win2) &&
      win2.Replace('/', '\\') == "D:\\Game", "TryPosixDrivePath WSL 形式");
Check(!PairingPolicy.TryPosixDrivePath("/usr/local/bin", out _), "非盘符首段不转换");
Check(!PairingPolicy.TryPosixDrivePath("/mnt/usb/x", out _), "/mnt/ 多字母段不转换");
Check(!PairingPolicy.TryPosixDrivePath("C:\\x", out _), "Windows 路径不进 POSIX 分支");
t = PairingPolicy.Resolve("/c/Users/z/Dev/MyGame", winProbed, null);
Check(t.Kind == PairTargetKind.ByPath && t.Pipe!.ProjectName == "mygame", "Git Bash /c/... 命中 C:\\ 工程");
t = PairingPolicy.Resolve("/mnt/d/Dev/BioMed", winProbed, null);
Check(t.Kind == PairTargetKind.ByPath && t.Pipe!.ProjectName == "biomed", "WSL /mnt/d/... 命中 D:\\ 工程");
t = PairingPolicy.Resolve("/c/Users/z/Dev/MyGame2", winProbed, null);
Check(t.Kind == PairTargetKind.NotFound, "POSIX 形式无命中 → NotFound（不猜）");
t = PairingPolicy.Resolve("/z/Game", winProbed, null);
Check(t.Kind == PairTargetKind.NotFound, "盘符无 live pipe（/z/...）→ NotFound，行为明确");
t = PairingPolicy.Resolve("/usr/local/bin", winProbed, null);
Check(t.Kind == PairTargetKind.NotFound, "/usr/... 不转换 → NotFound");
// Windows 原生形式与 POSIX 形式并存时同一工程两个写法都命中
t = PairingPolicy.Resolve("C:\\Users\\z\\Dev\\MyGame", winProbed, null);
Check(t.Kind == PairTargetKind.ByPath && t.Pipe!.ProjectName == "mygame", "Windows 原生形式不回归");

// ── 7. PairingPolicy.Resolve：自动策略（0/1/N+cwd/歧义） ──
t = PairingPolicy.Resolve(null, Array.Empty<PipeInfo>(), "/Users/z");
Check(t.Kind == PairTargetKind.None, "0 实例 → None");
t = PairingPolicy.Resolve(null, probed2, "/Users/z/Dev/MyGame/Assets/Scripts");
Check(t.Kind == PairTargetKind.CwdUnique && t.Pipe!.ProjectName == "mygame", "cwd 在工程内 → 唯一命中");
t = PairingPolicy.Resolve(null, probed2, "/Users/z/Dev");
Check(t.Kind == PairTargetKind.Ambiguous, "cwd 是两个工程的父目录 → 不猜，Ambiguous");
t = PairingPolicy.Resolve(null, probed2, null);
Check(t.Kind == PairTargetKind.Ambiguous, "多实例无 cwd → Ambiguous");
t = PairingPolicy.Resolve(null, new[] { probed2[0] }, null);
Check(t.Kind == PairTargetKind.Single && t.Pipe == probed2[0], "单实例 → Single（无需 cwd）");
var remoteOnly = new List<PipeInfo>
{
    new() { Name = "unity_use_runtime_app_1234abcd", ProjectName = "runtime_app", Host = "10.0.0.5", Port = 62211, ProjectPath = "/builds/App" },
};
t = PairingPolicy.Resolve(null, remoteOnly, "/somewhere/else");
Check(t.Kind == PairTargetKind.Single && t.Pipe!.IsRemote, "单远程实例 → Single（cwd 无关）");
// 远程实例也参与 cwd 消歧（构建目录里工作时命中属正确语义）
t = PairingPolicy.Resolve(null, probed2.Concat(remoteOnly).ToList(), "/builds/App");
Check(t.Kind == PairTargetKind.CwdUnique && t.Pipe!.IsRemote, "cwd 消歧覆盖远程实例");

// ── 8. PairingPolicy.ReresolveConfig：自愈迁移 ──
var legacyConfig = new ConnectionConfig { Name = "unity_use_mygame" }; // 旧裸名、无 project_path
var healed = PairingPolicy.ReresolveConfig(legacyConfig, probed2);
Check(healed != null && healed.Name == "unity_use_mygame_ab12cd34" && healed.ProjectPath == "/Users/z/Dev/MyGame",
    "旧裸名配置 → 唯一基名命中自愈");
var namedConfig = new ConnectionConfig { Name = "unity_use_mygame_ab12cd34", ProjectPath = "/Users/z/Dev/MyGame" };
healed = PairingPolicy.ReresolveConfig(namedConfig, new List<PipeInfo>
{
    new() { Name = "unity_use_mygame_9988ccdd", ProjectName = "mygame", ProjectPath = "/Users/z/Dev/MyGame" },
});
Check(healed != null && healed.Name == "unity_use_mygame_9988ccdd", "project_path 精确自愈（哈希变化场景）");
healed = PairingPolicy.ReresolveConfig(namedConfig, probed2); // 名字还在
Check(healed == null, "配置名仍在枚举里 → 不动");
healed = PairingPolicy.ReresolveConfig(namedConfig, new List<PipeInfo>());
Check(healed == null, "零实例 → 不自愈");
var tcpConfig = new ConnectionConfig { Name = "1.2.3.4:62211", Host = "1.2.3.4", Port = 62211 };
Check(PairingPolicy.ReresolveConfig(tcpConfig, probed2) == null, "TCP 配置不自愈");
var ambConfig = new ConnectionConfig { Name = "unity_use_mygame" }; // 两个同名基名
healed = PairingPolicy.ReresolveConfig(ambConfig, probed2.Concat(new[]
{
    Pipe("unity_use_mygame_feed1234", "/Elsewhere/MyGame"),
}).ToList());
Check(healed == null, "同名基名多命中 → 宁可报错不猜");
var movedConfig = new ConnectionConfig { Name = "unity_use_mygame_ab12cd34", ProjectPath = "/Users/z/Dev/Moved" };
healed = PairingPolicy.ReresolveConfig(movedConfig, probed2);
Check(healed == null, "显式路径对不上 → 不按名猜");
healed = PairingPolicy.ReresolveConfig(namedConfig, new List<PipeInfo>
{
    new() { Name = "unity_use_other_1111aaaa", ProjectName = "other", ProjectPath = "/Other" },
    new() { Name = "unity_use_mygame_9988ccdd", ProjectName = "mygame", ProjectPath = "/Users/z/Dev/MyGame" },
});
Check(healed != null && healed.Token == null && healed.ProjectPath == "/Users/z/Dev/MyGame", "自愈保留 token 与路径");

// ── 9. PairingPolicy.TrySplitHostPort / ExpandUserPath ──
Check(PairingPolicy.TrySplitHostPort("localhost:62211", out var hh, out var pp2) && hh == "localhost" && pp2 == 62211, "TrySplitHostPort 正常");
Check(!PairingPolicy.TrySplitHostPort("host:0", out _, out _), "端口 0 拒绝");
Check(!PairingPolicy.TrySplitHostPort("host:99999", out _, out _), "端口越界拒绝");
Check(!PairingPolicy.TrySplitHostPort(":62211", out _, out _), "空主机拒绝");
Check(PairingPolicy.ExpandUserPath("~/x").EndsWith("x") &&
      PairingPolicy.ExpandUserPath("~/x").StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase),
      "ExpandUserPath ~/ 展开（分隔符随平台）");

// ── 10. ConnectionConfig round-trip（project_path 字段 + 旧格式兼容） ──
{
    var origDir = Directory.GetCurrentDirectory();
    var tmp = Path.Combine(Path.GetTempPath(), "unityuse-conn-test-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(tmp);
    try
    {
        Directory.SetCurrentDirectory(tmp);
        ConfigManager.ClearConnection();
        var note = ConfigManager.SaveConnection(new ConnectionConfig
        {
            Name = "unity_use_mygame_ab12cd34",
            Token = "secret",
            ProjectPath = "/Users/z/Dev/MyGame",
        });
        Check(note != null, "SaveConnection 首存返回目录新建提示");
        var loaded = ConfigManager.LoadConnection();
        Check(loaded != null && loaded.Name == "unity_use_mygame_ab12cd34" &&
              loaded.ProjectPath == "/Users/z/Dev/MyGame" && loaded.Token == "secret" && !loaded.IsTcp,
              "project_path/token round-trip");
        var again = ConfigManager.SaveConnection(loaded!);
        Check(again == null, "二次保存不重复唠叨");
        // 旧格式纯文本管道名仍可读
        File.WriteAllText(Path.Combine(tmp, ".unityuse", "connection"), "unity_use_legacy");
        var legacy = ConfigManager.LoadConnection();
        Check(legacy != null && legacy.Name == "unity_use_legacy" && legacy.ProjectPath == null, "旧纯文本格式兼容（project_path=null）");
        ConfigManager.ClearConnection();
        Check(ConfigManager.LoadConnection() == null, "ClearConnection 生效");
    }
    finally
    {
        Directory.SetCurrentDirectory(origDir);
        try { Directory.Delete(tmp, recursive: true); } catch { }
    }
}

Console.WriteLine(failures == 0
    ? $"OK: {checks} connection-logic checks passed"
    : $"FAIL: {failures}/{checks} checks failed");
return failures == 0 ? 0 : 1;
