# Run the full NovaUnityUse package test suite headlessly (no GUI, no live editor).
#
#   powershell tools/headless-tests/run-tests.ps1
#
# Launches Unity in batchmode against tools/HeadlessTestProject and invokes
# UnityUse.Test.Editor.AntlrTestRunner.RunHeadless, which reflectively runs every
# [Test] in UnityMcp.Runtime.Tests + UnityMcp.Editor.Tests (bypasses the
# TestRunnerApi discovery gap and LogAssert policing). Results go to a file,
# failures exit with code 1. First run imports the host project (minutes);
# subsequent runs reuse the Library cache.
#
# Anti-hang behavior (2026-10): preflight kills stale headless Unity processes and
# removes a stale Temp\UnityLockfile; while Unity runs, a poll loop prints a progress
# line every ~15s (elapsed | log size | last log line) and warns when the log has not
# grown for 120s; -TimeoutSec (default 1800) kills the Unity process tree and exits 3.

param(
    [string]$UnityPath,
    [string]$ResultsPath,
    [string]$LogFile,
    # Alternate host project (e.g. HeadlessTestProject-u2021 for cross-version
    # verification runs against another Unity version). Keeps each version's
    # Library cache isolated so 2021/2022 verification runs don't thrash.
    [string]$HostProject,
    # Some tests may need a graphics device; add this switch if -nographics breaks them
    [switch]$WithGraphics,
    [switch]$SkipSetup,
    # Hard watchdog: kill the Unity process tree and exit 3 when exceeded.
    # Generous default — a legitimate first import can take minutes.
    [int]$TimeoutSec = 1800
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path "$PSScriptRoot\..\..").Path
if (-not $HostProject) { $HostProject = Join-Path $RepoRoot "tools\HeadlessTestProject" }
if (-not $ResultsPath) { $ResultsPath = Join-Path $RepoRoot "Temp\headless-results.txt" }
if (-not $LogFile)     { $LogFile = Join-Path $RepoRoot "Temp\headless-unity.log" }

# ── Preflight: leftovers from an aborted run would make this one hang silently.
# Only processes/locks tied to HeadlessTestProject are touched; other Unity
# instances (the user's interactive editors) are never matched.
$staleUnity = Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -and $_.CommandLine -like "*HeadlessTestProject*" }
foreach ($p in $staleUnity) {
    Write-Host ("[pre] killing stale headless Unity PID {0} (leftover from an aborted run)" -f $p.ProcessId)
    & taskkill /PID $p.ProcessId /T /F | Out-Null
}
$unityLock = Join-Path $HostProject "Temp\UnityLockfile"
if (Test-Path $unityLock) {
    Write-Host "[pre] removing stale Temp\UnityLockfile"
    Remove-Item $unityLock -Force -ErrorAction SilentlyContinue
}

New-Item -ItemType Directory -Force -Path (Split-Path $ResultsPath -Parent) | Out-Null

# Bootstrap (idempotent): host project + package junction + test framework
if (-not $SkipSetup) {
    & (Join-Path $PSScriptRoot "setup.ps1") -UnityPath $UnityPath
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[run] setup failed."
        exit $LASTEXITCODE
    }
}
elseif (-not $UnityPath) {
    # SkipSetup still needs the editor path for launch
    $hub = "C:\Program Files\Unity\Hub\Editor"
    $preferred = Get-ChildItem $hub -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like "2022.3*" -and (Test-Path (Join-Path $_.FullName "Editor\Unity.exe")) } |
        Sort-Object Name -Descending | Select-Object -First 1
    if (-not $preferred) { throw "Unity not found; pass -UnityPath." }
    $UnityPath = Join-Path $preferred.FullName "Editor\Unity.exe"
}

$unityExe = if ($UnityPath) { $UnityPath } else {
    # setup.ps1 already validated/discovered it; re-resolve the same way for launch
    $hub = "C:\Program Files\Unity\Hub\Editor"
    $preferred = Get-ChildItem $hub -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like "2022.3*" -and (Test-Path (Join-Path $_.FullName "Editor\Unity.exe")) } |
        Sort-Object Name -Descending | Select-Object -First 1
    if (-not $preferred) { throw "Unity not found; pass -UnityPath." }
    Join-Path $preferred.FullName "Editor\Unity.exe"
}

$sw = [System.Diagnostics.Stopwatch]::StartNew()

$unityArgs = @(
    "-batchmode",
    "-projectPath", "`"$HostProject`"",
    "-executeMethod", "UnityUse.Test.Editor.AntlrTestRunner.RunHeadless",
    "-unityuseResults=`"$ResultsPath`"",
    "-logFile", "`"$LogFile`""
)
if (-not $WithGraphics) { $unityArgs += "-nographics" }

# Unity.exe is a GUI-subsystem binary: PowerShell `&` does NOT wait for it.
# Start-Process -PassThru + polling below (instead of -Wait): the poll loop prints live
# progress from the Unity log so a normal multi-minute import is distinguishable from a
# deadlock (stale lock / license stall / frozen import) — no more silent waiting.
$argString = $unityArgs -join " "

Write-Host "[run] Unity: $unityExe"
Write-Host "[run] Args:  $argString"
Write-Host "[run] Log:   $LogFile"

# 删除上一轮的结果文件：Unity 编译失败/-executeMethod 未运行时不产出新文件，
# 不删的话下面会原样展示陈旧结果，把"没跑"伪装成"全过"
if (Test-Path $ResultsPath) { Remove-Item $ResultsPath -Force }

$proc = Start-Process -FilePath $unityExe -ArgumentList $argString -PassThru

$pollSec = 15
$stallWarnSec = 120
$lastLen = -2L
$lastGrow = $sw.Elapsed
while (-not $proc.HasExited) {
    Start-Sleep -Seconds $pollSec
    if ($proc.HasExited) { break }

    $len = -1L
    if (Test-Path $LogFile) { $len = (Get-Item $LogFile -ErrorAction SilentlyContinue).Length }

    if ($len -ne $lastLen) {
        $lastLen = $len
        $lastGrow = $sw.Elapsed
        $tail = $null
        if (Test-Path $LogFile) {
            $tail = (Get-Content $LogFile -Tail 1 -Encoding UTF8 -ErrorAction SilentlyContinue)
            if ($tail) { $tail = $tail.Trim() }
        }
        if ($tail -and $tail.Length -gt 110) { $tail = $tail.Substring(0, 110) + "..." }
        Write-Host ("[run] {0:mm\:ss} | log {1:N1}MB | {2}" -f $sw.Elapsed, ($len / 1MB), $tail)
    }
    elseif (($sw.Elapsed - $lastGrow).TotalSeconds -gt $stallWarnSec) {
        Write-Host ("[run] {0:mm\:ss} | WARNING: no log activity for {1:N0}s - possibly stuck (lock? license? import deadlock?)" -f $sw.Elapsed, ($sw.Elapsed - $lastGrow).TotalSeconds)
        if (Test-Path $LogFile) {
            Get-Content $LogFile -Tail 3 -Encoding UTF8 -ErrorAction SilentlyContinue | ForEach-Object {
                Write-Host ("        " + $_.Trim())
            }
        }
        # re-arm: keep warning (with tail) once per stall window instead of every poll
        $lastGrow = $sw.Elapsed
    }

    if ($sw.Elapsed.TotalSeconds -gt $TimeoutSec) {
        Write-Host ("[run] TIMEOUT after {0:N0}s - killing Unity process tree (exit 3)" -f $TimeoutSec)
        & taskkill /PID $proc.Id /T /F | Out-Null
        $proc.WaitForExit()
        if (Test-Path $LogFile) {
            Write-Host "----- Unity log tail -----"
            Get-Content $LogFile -Tail 30 -Encoding UTF8 -ErrorAction SilentlyContinue | Write-Host
        }
        exit 3
    }
}
$code = $proc.ExitCode
$sw.Stop()

Write-Host ""
Write-Host ("[run] Unity exited with {0} in {1}" -f $code, $sw.Elapsed.ToString("mm\:ss"))

# 编译错误兜底：junction 变更扫描偶发漏文件时，Unity 会用旧程序集跑完测试、
# 退出前才补扫编译失败（exit 1 但结果看着全绿）。日志里出现 error CS 即按失败处理
$compileErrors = Select-String -Path $LogFile -Pattern "error CS" -ErrorAction SilentlyContinue | Select-Object -First 5
if ($compileErrors) {
    Write-Host "[run] COMPILE ERRORS in Unity log (any results below ran against STALE code):"
    foreach ($e in $compileErrors) { Write-Host ("    " + $e.Line.Trim()) }
    exit 1
}

# 编译警告门（2026-12-01）：CS 警告只在"装了包的宿主编辑器"控制台可见——sln 不编译
# UnityUsePackage，headless 工程裸（无第三方包），这里的 warning CS 即包内警告全集
# （CS8632 系列 2026-11-28/30 批次实测：测试文件漏 #nullable enable，三台质量门都没拦住，
# 只有 biomed 控制台如实显示）。有 CS 警告即失败——与 corpus 基线同款的零容忍；
# 真需要豁免时在源头修（或 assembly-level pragma 并注明 ticket），不在门上开洞
$compileWarnings = Select-String -Path $LogFile -Pattern "warning CS" -ErrorAction SilentlyContinue
if ($compileWarnings) {
    $unique = $compileWarnings | ForEach-Object { $_.Line.Trim() } | Select-Object -Unique
    Write-Host ("[run] COMPILE WARNINGS in Unity log: {0} occurrence(s), {1} distinct (failing the run):" -f $compileWarnings.Count, $unique.Count)
    foreach ($w in ($unique | Select-Object -First 5)) { Write-Host ("    " + $w) }
    Write-Host "[run] Fix at the source (or pragma + ticket) - warnings are host-editor-visible even when this gate is blind."
    exit 1
}

if (Test-Path $ResultsPath) {
    Write-Host "----- results (tail) -----"
    Get-Content $ResultsPath -Tail 40 | Write-Host
    Write-Host "----- full results: $ResultsPath -----"
}
else {
    Write-Host "[run] No results file at $ResultsPath - the entry method likely never ran."
    Write-Host "[run] Check the log tail below (compile errors prevent -executeMethod):"
    Get-Content $LogFile -Tail 30 -ErrorAction SilentlyContinue | Write-Host
}

exit $code
