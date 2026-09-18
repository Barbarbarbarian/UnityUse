<#
.SYNOPSIS
    Sync UnityUsePackage/package.json version from Directory.Build.props.

.DESCRIPTION
    Directory.Build.props <Version> is the single source of truth for the version
    number. This script propagates it into UnityUsePackage/package.json's
    "version" field. Never hand-edit that field.

    With -Check, only verifies and exits 1 on drift (used by the CI
    version-sync job). publish.ps1 calls the sync automatically before
    copying the Unity package.

.EXAMPLE
    pwsh tools/sync-package-version.ps1          # sync (idempotent)
    pwsh tools/sync-package-version.ps1 -Check   # verify only, exit 1 on drift
#>

param([switch]$Check)

$ErrorActionPreference = "Stop"

# Dual-compatible with Windows PowerShell 5.1 and pwsh 7 (same as the
# headless test scripts). No `exit` on success paths: this script is also
# invoked via `&` from publish.ps1, where `exit` would kill the caller.

$RepoRoot = Split-Path -Parent $PSScriptRoot
$BuildPropsPath = Join-Path $RepoRoot "Directory.Build.props"
$PackageJsonPath = Join-Path $RepoRoot "UnityUsePackage/package.json"

# 1. Canonical version from Directory.Build.props
if (-not (Test-Path $BuildPropsPath)) { throw "Directory.Build.props not found: $BuildPropsPath" }
$xml = [xml](Get-Content $BuildPropsPath)
$PropsVersion = $xml.Project.PropertyGroup.Version
if (-not $PropsVersion) { throw "No <Version> element found in $BuildPropsPath" }

# 2. package.json as raw text (surgical replace preserves formatting/line endings)
if (-not (Test-Path $PackageJsonPath)) { throw "package.json not found: $PackageJsonPath" }
$json = [System.IO.File]::ReadAllText($PackageJsonPath)
$hasBom = $json[0] -eq [char]0xFEFF
if ($hasBom) { $json = $json.Substring(1) }

$match = [regex]::Match($json, '(?m)^\s*"version"\s*:\s*"([^"]*)"')
if (-not $match.Success) { throw "No `"version`" field found in $PackageJsonPath" }
$JsonVersion = $match.Groups[1].Value

if ($JsonVersion -eq $PropsVersion) {
    Write-Host "Version in sync: $PropsVersion"
    return
}

if ($Check) {
    # Plain stderr + exit (not Write-Error): under $ErrorActionPreference=Stop a
    # Write-Error would throw a formatted/truncated error record instead of this line.
    [Console]::Error.WriteLine("Version drift: Directory.Build.props = '$PropsVersion' but UnityUsePackage/package.json = '$JsonVersion'. Run: pwsh tools/sync-package-version.ps1 (publish.ps1 syncs automatically), then commit both files together.")
    exit 1
}

$g = $match.Groups[1]
$updated = $json.Substring(0, $g.Index) + $PropsVersion + $json.Substring($g.Index + $g.Length)
[System.IO.File]::WriteAllText($PackageJsonPath, $updated, (New-Object System.Text.UTF8Encoding($hasBom)))
Write-Host "Synced UnityUsePackage/package.json: $JsonVersion -> $PropsVersion"
