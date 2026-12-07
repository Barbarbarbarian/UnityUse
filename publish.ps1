<#
.SYNOPSIS
    UnityUse publish and package script

.DESCRIPTION
    Publish UnityUse project as distributable format, including CLI, MCP Server, Unity Package
    and the DSH plugin bundle (npm tarball under unity_use_dsh_plugin/).
    The CLI and MCP Server binaries are built by their component-level publish
    scripts (UnityUseCli/publish.ps1, UnityMcpServer/publish.ps1); this script
    orchestrates them and assembles the shared payload (Unity package, docs,
    IDE plugins) into the per-platform output tree.

.PARAMETER Version
    Version number in X.Y.Z format (e.g. 1.0.0), optional — overrides ONLY the
    output directory/zip naming. Assemblies and the Unity package always carry
    the version from Directory.Build.props (single source of truth); prefer
    bumping Directory.Build.props and omitting -Version.

.PARAMETER Platform
    Target platform: win-x64, linux-x64, osx-x64, osx-arm64, all (default: win-x64)

.EXAMPLE
    ./publish.ps1 -Version "0.0.1" -Platform "win-x64"
    ./publish.ps1 -Platform "all"            # version from Directory.Build.props
#>

param(
    [Parameter(Mandatory = $false)]
    [string]$Version,

    [Parameter(Mandatory = $false)]
    [ValidateSet("win-x64", "linux-x64", "osx-x64", "osx-arm64", "all")]
    [string]$Platform = "win-x64"
)

$ErrorActionPreference = "Stop"

# Version source of truth: Directory.Build.props. -Version only renames output.
$buildProps = Join-Path $PSScriptRoot "Directory.Build.props"
$PropsVersion = $null
if (Test-Path $buildProps) {
    $xml = [xml](Get-Content $buildProps)
    $PropsVersion = $xml.Project.PropertyGroup.Version
}
if (-not $Version) {
    $Version = $PropsVersion
} elseif ($PropsVersion -and ($Version.TrimStart('v') -ne $PropsVersion)) {
    Write-Warning "-Version '$Version' renames the output only; assemblies and the Unity package still carry Directory.Build.props version '$PropsVersion'. Bump Directory.Build.props instead."
}

# Validate version format (allow optional v prefix)
$verRegex = [regex]'v?\d+\.\d+\.\d+'
if ($verRegex.IsMatch($Version)) {
    $Version = $Version -replace '^v', ''
} else {
    Write-Error "Invalid version format: '$Version', expected X.Y.Z (e.g. 1.0.0) or vX.Y.Z. Provide -Version or define <Version> in Directory.Build.props."
    exit 1
}

# Keep UnityUsePackage/package.json's version field in sync with
# Directory.Build.props (single source of truth) before the package is copied.
& (Join-Path $PSScriptRoot "tools/sync-package-version.ps1")

# Same for the dsh-plugin bundle: its package.json version is derived too
# (plugin-manager identifies bundles by name@version; keep it on the repo version).
$DshPluginDir = Join-Path $PSScriptRoot "dsh-plugin"
$DshPluginManifest = Join-Path $DshPluginDir "package.json"
if (Test-Path $DshPluginManifest) {
    $manifest = Get-Content $DshPluginManifest -Raw | ConvertFrom-Json
    if ($manifest.version -ne $Version) {
        $manifest.version = $Version
        $manifest | ConvertTo-Json -Depth 10 | Set-Content $DshPluginManifest -NoNewline
        Write-Host "dsh-plugin/package.json version synced to $Version" -ForegroundColor DarkGray
    }
}

# Project root directory
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$OutputRoot = Join-Path $ScriptDir "Publish"
$VersionDir = Join-Path $OutputRoot "UnityUse_$Version"

# Source file paths
$VscodeExtDir = Join-Path $ScriptDir "IdePlugins/VSCode/ucmd-syntax"

# Latest directory (without version number)
$LatestDir = Join-Path $OutputRoot "UnityUse_Latest"

# Determine platforms to build
$Platforms = if ($Platform -eq "all") {
    @("win-x64", "linux-x64", "osx-x64", "osx-arm64")
} else {
    @($Platform)
}

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "UnityUse Publish Script" -ForegroundColor Cyan
Write-Host "Version: $Version" -ForegroundColor Cyan
Write-Host "Platform: $Platform" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

# Package VSCode extension as VSIX (platform-independent, only once)
$VsixOutputPath = $null
Write-Host "`nPackaging VSCode extension (VSIX)..." -ForegroundColor Yellow
Push-Location $VscodeExtDir
try {
    & npm run compile
    if ($LASTEXITCODE -ne 0) { throw "VSCode extension compile failed" }
    & npx @vscode/vsce package --allow-missing-repository
    if ($LASTEXITCODE -ne 0) { throw "VSIX packaging failed" }
    $VsixFile = Get-ChildItem -Path $VscodeExtDir -Filter "*.vsix" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($VsixFile) {
        $VsixOutputPath = $VsixFile.FullName
        Write-Host "  -> $($VsixFile.Name)" -ForegroundColor Green
    } else {
        Write-Warning "VSIX file not found after packaging"
    }
}
finally {
    Pop-Location
}

# Package the dsh-plugin bundle as an npm tarball (platform-independent, only once).
# pnpm pack runs the prepack script, which copies repo Docs/Embedded into the
# bundle (single doc source shared with the C# binaries), then packs lib/ +
# cordis.patch.yml + Docs/ per the package.json `files` manifest.
$DshTgzPath = $null
Write-Host "`nPackaging dsh-plugin bundle (tgz)..." -ForegroundColor Yellow
Push-Location $DshPluginDir
try {
    # npx（不经 `pnpm run`）：绕开 pnpm 的 deps-status 预检——它会在版本号
    # 变更后尝试交互式重装 node_modules，CI/无 TTY 环境直接失败
    & npx tsdown
    if ($LASTEXITCODE -ne 0) { throw "dsh-plugin build (tsdown) failed" }
    & pnpm pack
    if ($LASTEXITCODE -ne 0) { throw "dsh-plugin pack failed" }
    $DshTgz = Get-ChildItem -Path $DshPluginDir -Filter "unityuse-client-plugin-dsh-*.tgz" |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($DshTgz) {
        $DshTgzPath = $DshTgz.FullName
        Write-Host "  -> $($DshTgz.Name)" -ForegroundColor Green
    } else {
        throw "dsh-plugin tarball not found after packing"
    }
}
finally {
    Pop-Location
}

# Process each platform. With more than one platform the pipelines run as
# isolated child pwsh processes (works on both Windows PowerShell 5.1 and
# pwsh 7), dispatched only after the shared one-time payloads (VSIX, dsh
# tarball) exist. Start-Job was rejected here: its -ArgumentList binds strictly
# positionally and nested arrays do not round-trip, so the platform script's
# named parameters got mangled. A plain child process gets normal command-line
# parameter binding, a real exit code, and per-platform log files. Every
# platform builds in a private --artifacts-path tree (tools/publish-platform.ps1)
# so concurrent dotnet publishes never share obj/project.assets.json or the
# UnityUseCore bin — the in-tree restore/clean ritual races when run
# concurrently.
$PlatformScript = Join-Path $ScriptDir "tools/publish-platform.ps1"
$ArtifactsRoot = Join-Path $ScriptDir "Temp/publish-artifacts"
if (Test-Path $ArtifactsRoot) { Remove-Item -Path $ArtifactsRoot -Recurse -Force }
New-Item -ItemType Directory -Path $ArtifactsRoot -Force | Out-Null

$ShellExe = if ($PSVersionTable.PSEdition -eq "Core") { "pwsh" } else { "powershell" }

$Processes = @{}
foreach ($TargetPlatform in $Platforms) {
    $ScriptArgs = @(
        "-ScriptDir", $ScriptDir,
        "-TargetPlatform", $TargetPlatform,
        "-Version", $Version,
        "-VersionDir", $VersionDir,
        "-LatestDir", $LatestDir,
        "-OutputRoot", $OutputRoot,
        "-ArtifactsRoot", (Join-Path $ArtifactsRoot $TargetPlatform)
    )
    if ($VsixOutputPath) { $ScriptArgs += @("-VsixOutputPath", $VsixOutputPath) }
    if ($DshTgzPath)     { $ScriptArgs += @("-DshTgzPath", $DshTgzPath) }

    if ($Platforms.Count -gt 1) {
        Write-Host "Scheduling platform process: $TargetPlatform" -ForegroundColor Green
        # Quote every argument (Start-Process -ArgumentList joins with spaces and
        # never adds quotes itself — a path containing a space would silently split).
        $ChildArgs = @("-NoProfile", "-File", $PlatformScript) + $ScriptArgs
        $CmdLine = ($ChildArgs | ForEach-Object { '"{0}"' -f $_ }) -join ' '
        $StdOutLog = Join-Path $ArtifactsRoot "$TargetPlatform.stdout.log"
        $StdErrLog = Join-Path $ArtifactsRoot "$TargetPlatform.stderr.log"
        $proc = Start-Process -FilePath $ShellExe -ArgumentList $CmdLine `
            -WorkingDirectory $ScriptDir -NoNewWindow -PassThru `
            -RedirectStandardOutput $StdOutLog -RedirectStandardError $StdErrLog
        $Processes[$TargetPlatform] = @{ Process = $proc; StdOut = $StdOutLog; StdErr = $StdErrLog }
    } else {
        # 命名实参直呼：@array 展开是按位置绑定，会把 "-TargetPlatform" 等参数名
        # 当位置实参喂给子脚本（cc63d48 引入，单平台分支必炸——多平台走上面的
        # Start-Process 命令行路径不受影响）。
        & $PlatformScript -ScriptDir $ScriptDir -TargetPlatform $TargetPlatform `
            -Version $Version -VersionDir $VersionDir -LatestDir $LatestDir `
            -OutputRoot $OutputRoot -ArtifactsRoot (Join-Path $ArtifactsRoot $TargetPlatform) `
            -VsixOutputPath $VsixOutputPath -DshTgzPath $DshTgzPath
    }
}

if ($Processes.Count -gt 0) {
    Write-Host "`nWaiting for $($Processes.Count) platform processes..." -ForegroundColor Cyan
    $FailedPlatforms = @()
    foreach ($TargetPlatform in $Platforms) {
        if (-not $Processes.ContainsKey($TargetPlatform)) { continue }
        $info = $Processes[$TargetPlatform]
        $info.Process.WaitForExit()
        if (Test-Path $info.StdOut) {
            Get-Content -Path $info.StdOut -Encoding UTF8 | ForEach-Object { Write-Host $_ }
        }
        if ($info.Process.ExitCode -ne 0) {
            $FailedPlatforms += $TargetPlatform
            if (Test-Path $info.StdErr) {
                Get-Content -Path $info.StdErr -Encoding UTF8 | ForEach-Object { Write-Host $_ -ForegroundColor Red }
            }
            Write-Host "Platform $TargetPlatform exited with code $($info.Process.ExitCode)" -ForegroundColor Red
        }
    }
    if ($FailedPlatforms.Count -gt 0) {
        throw "Platform publish failed: $($FailedPlatforms -join ', ') — see per-platform logs in $ArtifactsRoot"
    }
}

# SHA-256 checksums for the archives this run produces, written in canonical
# platform order after all platform jobs finish (the pre-parallelization loop
# appended per platform as it went — concurrent appends would race and
# completion order is nondeterministic).
# Two files, matching the two distribution channels:
#   SHA256SUMS        — the four platform archives (uploaded to the GitHub release)
#   SHA256SUMS-skills — the four standalone skill bundles (kept local for hub
#                       uploads per NU-168/NU-78; NOT release-page assets —
#                       posting both kinds on one page confused the download
#                       decision, 2026-12-07)
# Trust chain for the binaries: open source + companion .pdb symbols + verify
# the build yourself — see README "发布物校验与可审计性".
$ChecksumFile = Join-Path $OutputRoot "SHA256SUMS"
$SkillChecksumFile = Join-Path $OutputRoot "SHA256SUMS-skills"
if (Test-Path $ChecksumFile) { Remove-Item $ChecksumFile -Force }
if (Test-Path $SkillChecksumFile) { Remove-Item $SkillChecksumFile -Force }
$checksumLines = [System.Collections.Generic.List[string]]::new()
$skillChecksumLines = [System.Collections.Generic.List[string]]::new()
foreach ($TargetPlatform in $Platforms) {
    $ext = if ($TargetPlatform -like "linux-*" -or $TargetPlatform -like "osx-*") { ".tar.gz" } else { ".zip" }
    $ZipFile = Join-Path $OutputRoot "UnityUse_${Version}_${TargetPlatform}$ext"
    if (-not (Test-Path $ZipFile)) { throw "Archive missing after publish: $ZipFile" }
    $ArchiveHash = (Get-FileHash -Algorithm SHA256 -Path $ZipFile).Hash.ToLower()
    $checksumLines.Add("$ArchiveHash  UnityUse_${Version}_${TargetPlatform}$ext")
    $SkillZipFile = Join-Path $OutputRoot "UnityUse_skill_${Version}_${TargetPlatform}.zip"
    if (-not (Test-Path $SkillZipFile)) { throw "Skill archive missing after publish: $SkillZipFile" }
    $SkillHash = (Get-FileHash -Algorithm SHA256 -Path $SkillZipFile).Hash.ToLower()
    $skillChecksumLines.Add("$SkillHash  UnityUse_skill_${Version}_${TargetPlatform}.zip")
}
# LF 行尾（unix 上 sha256sum -c 会把 CRLF 的 \r 当文件名的一部分）——显式 LF + 无 BOM
$Utf8NoBom = [System.Text.UTF8Encoding]::new($false)
[System.IO.File]::WriteAllText($ChecksumFile, (($checksumLines -join "`n") + "`n"), $Utf8NoBom)
[System.IO.File]::WriteAllText($SkillChecksumFile, (($skillChecksumLines -join "`n") + "`n"), $Utf8NoBom)

Write-Host "`n========================================" -ForegroundColor Cyan
Write-Host "Publish completed!" -ForegroundColor Cyan
Write-Host "Output directory: $VersionDir" -ForegroundColor Cyan
Write-Host "Latest directory: $LatestDir" -ForegroundColor Cyan

if ($Platform -eq "all") {
    Write-Host "Generated packages:" -ForegroundColor Cyan
    foreach ($TargetPlatform in $Platforms) {
        $ext = if ($TargetPlatform -like "linux-*" -or $TargetPlatform -like "osx-*") { ".tar.gz" } else { ".zip" }
        $file = Join-Path $OutputRoot "UnityUse_${Version}_${TargetPlatform}$ext"
        if (Test-Path $file) {
            $Size = (Get-Item $file).Length / 1MB
            Write-Host "  - UnityUse_${Version}_${TargetPlatform}$ext ($([math]::Round($Size, 2)) MB)" -ForegroundColor White
        }
        $skillFile = Join-Path $OutputRoot "UnityUse_skill_${Version}_${TargetPlatform}.zip"
        if (Test-Path $skillFile) {
            $Size = (Get-Item $skillFile).Length / 1MB
            Write-Host "  - UnityUse_skill_${Version}_${TargetPlatform}.zip ($([math]::Round($Size, 2)) MB)" -ForegroundColor White
        }
    }
} else {
    $ext = if ($Platform -like "linux-*" -or $Platform -like "osx-*") { ".tar.gz" } else { ".zip" }
    $file = Join-Path $OutputRoot "UnityUse_${Version}_${Platform}$ext"
    if (Test-Path $file) {
        $Size = (Get-Item $file).Length / 1MB
        Write-Host "Generated package: UnityUse_${Version}_${Platform}$ext ($([math]::Round($Size, 2)) MB)" -ForegroundColor Cyan
    }
    $skillFile = Join-Path $OutputRoot "UnityUse_skill_${Version}_${Platform}.zip"
    if (Test-Path $skillFile) {
        $Size = (Get-Item $skillFile).Length / 1MB
        Write-Host "Skill bundle: UnityUse_skill_${Version}_${Platform}.zip ($([math]::Round($Size, 2)) MB)" -ForegroundColor Cyan
    }
}

Write-Host "========================================" -ForegroundColor Cyan
