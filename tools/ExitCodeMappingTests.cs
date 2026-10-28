#:project ../UnityUseCore/UnityUseCore.csproj
// 退出码映射锁定测试（ConnectionLogicTests 同侪）：ExitCodeMap 决策表、Retry 指引、
// help 表完整性。契约不变量：退出码 == f(error.type) 纯函数，已发布码永不改义——本测试就是锁。
// 测 Core 的 ExitCodeMap 而非 CLI 的 ExitCodes：CLI 工程是 self-contained exe，
// 不可被文件式应用引用（NETSDK1151）；CLI 侧 WriteError 的"码确实被设置"由
///活编辑器实测（G 表场景）端到端覆盖。
// CI build job `dotnet run tools/ExitCodeMappingTests.cs` 执行；纯逻辑无进程退出
// （ExitWithCurrentCode 会终止测试进程，不在此覆盖）。

using System;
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

// ── 1. type → 码决策表（每类一例 + 未知 type 兜底）──
var table = new (string type, int expected)[]
{
    ("unity", 1),
    ("cli", 2),
    ("connection", 3),
    ("protocol", 4),
    ("timeout", 5),
};
foreach (var (type, expected) in table)
    Check(ExitCodeMap.Map(type) == expected, $"Map({type}) == {expected}");

Check(ExitCodeMap.Map("no-such-type") == 1, "Map(unknown) falls back to 1 (unity)");
Check(ExitCodeMap.Map("") == 1, "Map(\"\") falls back to 1");

// ── 2. Retry 指引（码级：可等环境恢复后原样重跑）──
Check(ExitCodeMap.IsRetryable("connection"), "connection retryable");
Check(ExitCodeMap.IsRetryable("timeout"), "timeout retryable");
Check(!ExitCodeMap.IsRetryable("unity"), "unity NOT retryable");
Check(!ExitCodeMap.IsRetryable("cli"), "cli NOT retryable");
Check(!ExitCodeMap.IsRetryable("protocol"), "protocol NOT retryable");

// ── 3. 表完整性：码唯一、行内 type↔码自洽、信号码在位 ──
var codes = ExitCodeMap.Table.Select(r => r.Code).ToList();
Check(codes.Count == codes.Distinct().Count(), "table codes unique");
Check(codes.Order().SequenceEqual(new[] { 0, 1, 2, 3, 4, 5, 130, 143 }), "table codes = {0,1,2,3,4,5,130,143}");
foreach (var r in ExitCodeMap.Table.Where(r => r.Type != ""))
    Check(ExitCodeMap.Map(r.Type) == r.Code, $"table row {r.Name}: Map({r.Type}) == {r.Code}");
Check(ExitCodeMap.Table.All(r => r.Meaning.Length > 0), "every table row has a meaning");

// ── 4. help 表渲染 ──
var help = ExitCodeMap.HelpTable();
Check(help.Contains("130") && help.Contains("INTERRUPTED"), "HelpTable includes SIGINT row");
Check(help.Contains("error.type"), "HelpTable carries the branch-on-code-then-type guidance");

Console.WriteLine($"exit-code mapping: passed={checks - failures} failed={failures}");
return failures == 0 ? 0 : 1;
