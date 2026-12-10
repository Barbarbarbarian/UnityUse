<#
.SYNOPSIS
    Sync derived version fields from Directory.Build.props.

.DESCRIPTION
    Directory.Build.props <Version> is the single source of truth for the version
    number. This script propagates it into every derived version location:
      - UnityUsePackage/package.json "version" field (never hand-edit)
      - UnityUseSkill/Template/SKILL.md frontmatter "version:" (hub distribution)
      - UnityUseTsCli/package.json "version" field (TypeScript CLI engine; its
        `version` command and build identity are stamped from it at bundle time)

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
$SkillMdPath = Join-Path $RepoRoot "UnityUseSkill/Template/SKILL.md"
$TsCliPackageJsonPath = Join-Path $RepoRoot "UnityUseTsCli/package.json"

# 1. Canonical version from Directory.Build.props
if (-not (Test-Path $BuildPropsPath)) { throw "Directory.Build.props not found: $BuildPropsPath" }
$xml = [xml](Get-Content $BuildPropsPath)
$PropsVersion = $xml.Project.PropertyGroup.Version
if (-not $PropsVersion) { throw "No <Version> element found in $BuildPropsPath" }

# 2. package.json version (surgical replace preserves formatting/line endings)
if (-not (Test-Path $PackageJsonPath)) { throw "package.json not found: $PackageJsonPath" }
$json = [System.IO.File]::ReadAllText($PackageJsonPath)
$jsonHasBom = $json[0] -eq [char]0xFEFF
if ($jsonHasBom) { $json = $json.Substring(1) }

$match = [regex]::Match($json, '(?m)^\s*"version"\s*:\s*"([^"]*)"')
if (-not $match.Success) { throw "No `"version`" field found in $PackageJsonPath" }
$JsonVersion = $match.Groups[1].Value

# 3. SKILL.md frontmatter version (hub distribution; same surgical approach)
if (-not (Test-Path $SkillMdPath)) { throw "SKILL.md not found: $SkillMdPath" }
$skillMd = [System.IO.File]::ReadAllText($SkillMdPath)
$skillHasBom = $skillMd[0] -eq [char]0xFEFF
if ($skillHasBom) { $skillMd = $skillMd.Substring(1) }

$skillMatch = [regex]::Match($skillMd, '(?m)^version:\s*"([^"]+)"')
if (-not $skillMatch.Success) { throw "No frontmatter `"version:`" field found in $SkillMdPath" }
$SkillVersion = $skillMatch.Groups[1].Value

# 3b. UnityUseTsCli/package.json version (TypeScript CLI engine; same surgical approach)
if (-not (Test-Path $TsCliPackageJsonPath)) { throw "package.json not found: $TsCliPackageJsonPath" }
$tsCliJson = [System.IO.File]::ReadAllText($TsCliPackageJsonPath)
$tsCliHasBom = $tsCliJson[0] -eq [char]0xFEFF
if ($tsCliHasBom) { $tsCliJson = $tsCliJson.Substring(1) }

$tsCliMatch = [regex]::Match($tsCliJson, '(?m)^\s*"version"\s*:\s*"([^"]*)"')
if (-not $tsCliMatch.Success) { throw "No `"version`" field found in $TsCliPackageJsonPath" }
$TsCliVersion = $tsCliMatch.Groups[1].Value

# 4. One combined verdict; each drifted file syncs independently
$drifts = @()
if ($JsonVersion -ne $PropsVersion) { $drifts += "UnityUsePackage/package.json = '$JsonVersion'" }
if ($SkillVersion -ne $PropsVersion) { $drifts += "SKILL.md frontmatter = '$SkillVersion'" }
if ($TsCliVersion -ne $PropsVersion) { $drifts += "UnityUseTsCli/package.json = '$TsCliVersion'" }

if ($drifts.Count -eq 0) {
    Write-Host "Version in sync: $PropsVersion"
    return
}

if ($Check) {
    # Plain stderr + exit (not Write-Error): under $ErrorActionPreference=Stop a
    # Write-Error would throw a formatted/truncated error record instead of this line.
    [Console]::Error.WriteLine("Version drift: Directory.Build.props = '$PropsVersion' but $($drifts -join '; '). Run: pwsh tools/sync-package-version.ps1 (publish.ps1 syncs automatically), then commit together.")
    exit 1
}

if ($JsonVersion -ne $PropsVersion) {
    $g = $match.Groups[1]
    $updated = $json.Substring(0, $g.Index) + $PropsVersion + $json.Substring($g.Index + $g.Length)
    [System.IO.File]::WriteAllText($PackageJsonPath, $updated, (New-Object System.Text.UTF8Encoding($jsonHasBom)))
    Write-Host "Synced UnityUsePackage/package.json: $JsonVersion -> $PropsVersion"
}

if ($SkillVersion -ne $PropsVersion) {
    $g = $skillMatch.Groups[1]
    $updated = $skillMd.Substring(0, $g.Index) + $PropsVersion + $skillMd.Substring($g.Index + $g.Length)
    [System.IO.File]::WriteAllText($SkillMdPath, $updated, (New-Object System.Text.UTF8Encoding($skillHasBom)))
    Write-Host "Synced SKILL.md frontmatter: $SkillVersion -> $PropsVersion"
}

if ($TsCliVersion -ne $PropsVersion) {
    $g = $tsCliMatch.Groups[1]
    $updated = $tsCliJson.Substring(0, $g.Index) + $PropsVersion + $tsCliJson.Substring($g.Index + $g.Length)
    [System.IO.File]::WriteAllText($TsCliPackageJsonPath, $updated, (New-Object System.Text.UTF8Encoding($tsCliHasBom)))
    Write-Host "Synced UnityUseTsCli/package.json: $TsCliVersion -> $PropsVersion"
}
