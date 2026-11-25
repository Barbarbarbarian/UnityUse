// CLI 命令面冻结契约测试（ConnectionLogicTests 同侪，NU-82）：加载构建产物里的
// UnityUseCli 程序集，反射发现全部 UnityCommandBase 子类 + CommandInterpreter 内建的
// 4 个本地命令，重建 help --json 的结构化 manifest（commands[] + exit_codes），与入库
// 基线 tools/cli-help-baseline.json 做语义比对（按 name 排序后逐字段深比——顺序是注册
// 顺序不是契约）。
//
// 为什么 LoadFrom 而不是 #:project：UnityUseCli.csproj 是 SelfContained 发布形态，
// 非自包含的文件式应用引用它会 NETSDK1151；直接加载 bin 产物反而更贴近契约本体——
// 测的就是"实际随包发布"的程序集。前置条件：先构建（CI build job 顺序保证；本地
// 先 dotnet build UnityUseCli -c Release）。为什么反射发现命令而不是复刻 Program.cs
// 清单：Program 加了命令而测试清单忘了同步时，复刻版会静默漏检——反射永远看到全部。
//
// 漂移即失败：新增/删除/改名命令、改别名、改描述、改 usage、改退出码表都要重拍基线
// （重拍 = 重新生成 help --json，人工确认后覆盖 tools/cli-help-baseline.json）。
// 这是 1.0 冻结契约的门禁：SKILL.md/用户脚本/agent 记忆都锚定这套名字。
//
// CI build job `dotnet run tools/CliHelpManifestTests.cs` 执行（windows，构建之后）。

using System.Reflection;
using System.Text.Json;

var failures = 0;
var rid = OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";
var dllPath = Path.Combine("UnityUseCli", "bin", "Release", "net10.0", rid, "UnityUse.dll");
if (!File.Exists(dllPath))
{
    Console.WriteLine($"FAIL: CLI build output not found: {dllPath} — build UnityUseCli first (dotnet build UnityUseCli -c Release)");
    return 1;
}
var cliAsm = Assembly.LoadFrom(Path.GetFullPath(dllPath));

// 1. 反射发现命令集（UnityCommandBase 非抽象子类）+ CommandInterpreter 内建命令
var unityCmdBase = cliAsm.GetType("UnityUse.Cli.Commands.UnityCommandBase")
    ?? throw new InvalidOperationException("UnityCommandBase not found in CLI assembly");
var interpreter = Activator.CreateInstance(cliAsm.GetType("UnityUse.Cli.CliFramework.CommandInterpreter")!)!;
var addCommand = interpreter.GetType().GetMethod("AddCommand")!;
foreach (var type in cliAsm.GetTypes())
{
    if (type.IsAbstract || !unityCmdBase.IsAssignableFrom(type)) continue;
    addCommand.Invoke(interpreter, new[] { Activator.CreateInstance(type) });
}

// 2. 反射重建 help --json 的 manifest 文档（HelpCommand --json 分支的同构）
static string Str(object o, string prop) => (string)(o.GetType().GetProperty(prop)!.GetValue(o) ?? null)!;
var commands = ((System.Collections.IEnumerable)interpreter.GetType().GetProperty("Commands")!.GetValue(interpreter)!)
    .Cast<object>()
    .Select(c => new Dictionary<string, object?>
    {
        ["name"] = Str(c, "Name"),
        ["alias"] = c.GetType().GetProperty("Alias")!.GetValue(c) ?? null,
        ["description"] = Str(c, "Description"),
        ["usage"] = Str(c, "Usage"),
    })
    .OrderBy(e => (string)e["name"]!)
    .ToList();

// 3. 读基线（cwd = 仓库根，与 ConnectionLogicTests/EmbeddedDocsCatalogTests 同约定）
var baselinePath = Path.Combine("tools", "cli-help-baseline.json");
if (!File.Exists(baselinePath))
{
    Console.WriteLine($"FAIL: baseline not found: {Path.GetFullPath(baselinePath)} (run from repo root)");
    return 1;
}
using var baselineDoc = JsonDocument.Parse(File.ReadAllText(baselinePath));

// 4. 命令面语义比对
var baselineCommands = baselineDoc.RootElement.GetProperty("commands").EnumerateArray()
    .Select(e => new Dictionary<string, object?>
    {
        ["name"] = e.GetProperty("name").GetString(),
        ["alias"] = e.TryGetProperty("alias", out var a) && a.ValueKind != JsonValueKind.Null ? a.GetString() : null,
        ["description"] = e.GetProperty("description").GetString(),
        ["usage"] = e.GetProperty("usage").GetString(),
    })
    .OrderBy(e => (string?)e["name"])
    .ToList();
var baselineByName = baselineCommands.ToDictionary(b => (string)b["name"]!, b => b);
foreach (var cur in commands)
{
    var name = (string)cur["name"]!;
    if (!baselineByName.TryGetValue(name, out var base0))
    {
        Console.WriteLine($"DRIFT command: '{name}' exists in code but NOT in baseline — new/renamed command? Re-shoot tools/cli-help-baseline.json");
        failures++;
        continue;
    }
    foreach (var field in new[] { "alias", "description", "usage" })
    {
        var cv = cur[field]?.ToString();
        var bv = base0[field]?.ToString();
        if (cv != bv)
        {
            Console.WriteLine($"DRIFT {name}.{field}:\n  baseline: {bv}\n  current : {cv}");
            failures++;
        }
    }
}
foreach (var base0 in baselineCommands)
{
    var name = (string)base0["name"]!;
    if (commands.All(c => (string)c["name"]! != name))
    {
        Console.WriteLine($"DRIFT command: '{name}' in baseline but MISSING from code — removed/renamed command? Re-shoot tools/cli-help-baseline.json");
        failures++;
    }
}

// 5. 退出码表语义比对
var baselineExits = baselineDoc.RootElement.GetProperty("exit_codes").EnumerateArray()
    .Select(e => new Dictionary<string, object?>
    {
        ["code"] = e.GetProperty("code").GetInt32(),
        ["name"] = e.GetProperty("name").GetString(),
        ["type"] = e.TryGetProperty("type", out var t) && t.ValueKind != JsonValueKind.Null ? t.GetString() : null,
        ["retry"] = e.GetProperty("retry").GetBoolean(),
        ["meaning"] = e.GetProperty("meaning").GetString(),
    })
    .OrderBy(e => (int)e["code"]!)
    .ToList();
object exitCodesObj = cliAsm.GetType("UnityUse.Cli.CliFramework.ExitCodes")!
    .GetProperty("Table")!.GetValue(null)!;
var currentExits = ((System.Collections.IEnumerable)exitCodesObj).Cast<object>()
    .Select(r =>
    {
        var ty = r.GetType();
        object F(string f) => ty.GetField(f)!.GetValue(r)!;
        return new Dictionary<string, object?>
        {
            ["code"] = (int)F("Item1"),
            ["name"] = (string)F("Item2"),
            // HelpCommand --json 对空 Type 的映射是 null，同构
            ["type"] = string.IsNullOrEmpty((string)F("Item3")) ? null : (string)F("Item3"),
            ["retry"] = (bool)F("Item4"),
            ["meaning"] = (string)F("Item5"),
        };
    })
    .OrderBy(e => (int)e["code"]!)
    .ToList();
foreach (var (cur, base0) in currentExits.Zip(baselineExits, (a, b) => (a, b)))
{
    foreach (var field in new[] { "name", "type", "retry", "meaning" })
    {
        var cv = cur[field]?.ToString();
        var bv = base0[field]?.ToString();
        if (cv != bv)
        {
            Console.WriteLine($"DRIFT exit_code {cur["code"]}.{field}:\n  baseline: {bv}\n  current : {cv}");
            failures++;
        }
    }
}
if (currentExits.Count != baselineExits.Count)
{
    Console.WriteLine($"DRIFT exit_codes count: baseline {baselineExits.Count} vs current {currentExits.Count}");
    failures++;
}

// 6. 结果
if (failures > 0)
{
    Console.WriteLine($"FAIL: {failures} drift finding(s) — the CLI surface is a frozen 1.0 contract; re-shoot tools/cli-help-baseline.json ONLY for intentional changes");
    return 1;
}
Console.WriteLine($"OK: CLI surface manifest matches baseline ({commands.Count} commands, {currentExits.Count} exit codes)");
return 0;
