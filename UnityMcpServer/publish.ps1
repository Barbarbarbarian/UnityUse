<#
.SYNOPSIS
    Publish UnityMcpServer (MCP Server) as a self-contained single-file binary.

.DESCRIPTION
    Component-level publish script. Builds the MCP Server executable and copies
    the MCP SKILL.md next to it. Runs standalone (default output:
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
Write-Host "UnityMcpServer publish ($Platform)" -ForegroundColor Cyan
Write-Host "Output: $OutputDir" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

# 1. Publish the server binary
Invoke-DotNetPublish -ProjectPath (Join-Path $PSScriptRoot "UnityMcpServer.csproj") -Runtime $Platform -OutputDir $OutputDir

# 2. Copy the MCP SKILL
$SkillDir = Join-Path $OutputDir "unity_use_mcp_skill"
New-Item -ItemType Directory -Path $SkillDir -Force | Out-Null
Copy-Item -Path (Join-Path $RepoRoot "NovaUnityMcpSkill/SKILL.md") -Destination (Join-Path $SkillDir "SKILL.md") -Force

Write-Host "UnityMcpServer publish completed: $OutputDir" -ForegroundColor Green
