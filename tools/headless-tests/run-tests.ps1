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

param(
    [string]$UnityPath,
    [string]$ResultsPath,
    [string]$LogFile,
    # Some tests may need a graphics device; add this switch if -nographics breaks them
    [switch]$WithGraphics,
    [switch]$SkipSetup
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path "$PSScriptRoot\..\..").Path
$HostProject = Join-Path $RepoRoot "tools\HeadlessTestProject"
if (-not $ResultsPath) { $ResultsPath = Join-Path $RepoRoot "Temp\headless-results.txt" }
if (-not $LogFile)     { $LogFile = Join-Path $RepoRoot "Temp\headless-unity.log" }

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
# Start-Process -Wait is the reliable way to get its exit code.
$argString = $unityArgs -join " "

Write-Host "[run] Unity: $unityExe"
Write-Host "[run] Args:  $argString"
Write-Host "[run] Log:   $LogFile"
$proc = Start-Process -FilePath $unityExe -ArgumentList $argString -Wait -PassThru
$code = $proc.ExitCode
$sw.Stop()

Write-Host ""
Write-Host ("[run] Unity exited with {0} in {1}" -f $code, $sw.Elapsed.ToString("mm\:ss"))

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
