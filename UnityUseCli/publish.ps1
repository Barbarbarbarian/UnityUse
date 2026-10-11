<#
.SYNOPSIS
    Publish UnityUseCli (CLI) as a self-contained single-file binary.

.DESCRIPTION
    Component-level publish script. Builds the CLI executable and copies the CLI
    SKILL.md and its reference docs next to it. Runs standalone (default output:
    ./releases/<Platform>/) and is also called by the repo-root publish.ps1 with
    an explicit -OutputDir. The assembly version always comes from
    Directory.Build.props.

.EXAMPLE
    ./publish.ps1                                # win-x64 into ./releases/win-x64/
    ./publish.ps1 -Platform linux-x64
    ./publish.ps1 -Platform win-x64 -OutputDir <dir>
#>

param(
    [Parameter(Mandatory = $false)]
    [ValidateSet("win-x64", "linux-x64", "osx-x64", "osx-arm64")]
    [string]$Platform = "win-x64",

    [Parameter(Mandatory = $false)]
    [string]$OutputDir = (Join-Path $PSScriptRoot "releases/$Platform")
)

$ErrorActionPreference = "Stop"

. (Join-Path $PSScriptRoot "../tools/PublishCommon.ps1")
$RepoRoot = Split-Path -Parent $PSScriptRoot

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "UnityUseCli publish ($Platform)" -ForegroundColor Cyan
Write-Host "Output: $OutputDir" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

# 1. Publish the CLI binary
$BinDir = Join-Path $OutputDir "bin"
Invoke-DotNetPublish -ProjectPath (Join-Path $PSScriptRoot "UnityUseCli.csproj") -Runtime $Platform -OutputDir $BinDir

# 2. Copy the CLI SKILL
Copy-Item -Path (Join-Path $RepoRoot "NovaUnityUseSkill/Template/SKILL.md") -Destination (Join-Path $OutputDir "SKILL.md") -Force

# 3. Copy reference docs
$ReferencesDir = Join-Path $OutputDir "references"
# 清空重建：发布产物必须确定性（防止已下线的参考文件残留在包里）
if (Test-Path $ReferencesDir) { Remove-Item -Recurse -Force $ReferencesDir }
New-Item -ItemType Directory -Path $ReferencesDir -Force | Out-Null
Copy-Item -Path (Join-Path $RepoRoot "Docs/CSharpCompatibility.md") -Destination (Join-Path $ReferencesDir "CSharpCompatibility.md") -Force
# 嵌入文档目录整树拷贝（工具章节文件 = script_ref/uis_ref 的单一源；SKILL.md 文档地图指向它们）
Copy-Item -Path (Join-Path $RepoRoot "Docs/Embedded/uis_ref") -Destination $ReferencesDir -Recurse -Force
Copy-Item -Path (Join-Path $RepoRoot "Docs/Embedded/script_ref") -Destination $ReferencesDir -Recurse -Force
Copy-Item -Path (Join-Path $RepoRoot "Docs/Embedded/workflow") -Destination $ReferencesDir -Recurse -Force
Copy-Item -Path (Join-Path $RepoRoot "Docs/KnownGotchas.md") -Destination (Join-Path $ReferencesDir "KnownGotchas.md") -Force
Copy-Item -Path (Join-Path $RepoRoot "Docs/ToolsDetail.md") -Destination (Join-Path $ReferencesDir "ToolsDetail.md") -Force
Copy-Item -Path (Join-Path $RepoRoot "Docs/VerificationPatterns.md") -Destination (Join-Path $ReferencesDir "VerificationPatterns.md") -Force
Copy-Item -Path (Join-Path $RepoRoot "Docs/RuntimePlayer.md") -Destination (Join-Path $ReferencesDir "RuntimePlayer.md") -Force

Write-Host "UnityUseCli publish completed: $OutputDir" -ForegroundColor Green
