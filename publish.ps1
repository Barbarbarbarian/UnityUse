<#
.SYNOPSIS
    Nova Unity MCP publish and package script

.DESCRIPTION
    Publish Nova Unity MCP project as distributable format, including CLI, MCP Server, Unity Package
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
$VersionDir = Join-Path $OutputRoot "NovaUnityUse_$Version"

# Source file paths
$CSharpCompatibilityFile = Join-Path $ScriptDir "Docs/CSharpCompatibility.md"
$UserManualFile = Join-Path $ScriptDir "Docs/UserManual.md"
$LicenseFile = Join-Path $ScriptDir "LICENSE"
$UnityPackageDir = Join-Path $ScriptDir "UnityUsePackage"
$VscodeExtDir = Join-Path $ScriptDir "IdePlugins/VSCode/ucmd-syntax"

# Latest directory (without version number)
$LatestDir = Join-Path $OutputRoot "NovaUnityUse_Latest"

# Determine platforms to build
$Platforms = if ($Platform -eq "all") {
    @("win-x64", "linux-x64", "osx-x64", "osx-arm64")
} else {
    @($Platform)
}

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "Nova Unity MCP Publish Script" -ForegroundColor Cyan
Write-Host "Version: $Version" -ForegroundColor Cyan
Write-Host "Platform: $Platform" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

function Copy-Directory {
    param(
        [string]$Source,
        [string]$Destination
    )

    if (Test-Path $Destination) {
        Remove-Item -Path $Destination -Recurse -Force
    }

    Copy-Item -Path $Source -Destination $Destination -Recurse -Force
}

function Compress-Output {
    param(
        [string]$SourceDir,
        [string]$OutputFile,
        [string]$TargetPlatform = "win-x64"
    )

    Write-Host "Compressing: $OutputFile" -ForegroundColor Yellow

    if (Test-Path $OutputFile) {
        Remove-Item -Path $OutputFile -Force
    }

    # Linux/macOS: use .tar.gz for proper permission preservation
    if ($TargetPlatform -like "linux-*" -or $TargetPlatform -like "osx-*") {
        # Set executable permission on binaries before archiving
        Get-ChildItem -Path $SourceDir -Recurse -File | Where-Object {
            $_.Extension -eq "" -or $_.Extension -eq ".exe" -or
            $_.Name -match '^UnityUse' -or $_.Name -match '^UnityMCP'
        } | ForEach-Object {
            try {
                # Mark as executable (chmod +x equivalent on Windows is for archive metadata)
                # On Linux/macOS host this works; on Windows host we preserve via tar
                $_.Attributes = $_.Attributes -band -bnot [System.IO.FileAttributes]::ReadOnly
            } catch { }
        }

        if ($IsLinux -or $IsMacOS) {
            # Native: use tar + gzip
            Push-Location $SourceDir
            try {
                & tar -czf $OutputFile *
            }
            finally {
                Pop-Location
            }
            if ($LASTEXITCODE -ne 0) { throw "tar failed for $OutputFile (exit $LASTEXITCODE)" }
        } else {
            # Windows host: prefer System32 bsdtar — MSYS tar (Git Bash PATH) resolves
            # "C:" as a remote host and fails the whole archive (diagnosed 2026-10-29);
            # the MSYS fallback needs --force-local. tar exit is checked: a failed
            # archive must fail the publish, not silently ship without it.
            $WinTar = Join-Path $env:SystemRoot "System32\tar.exe"
            if ((Test-Path $WinTar) -or (Get-Command "tar" -ErrorAction SilentlyContinue)) {
                Push-Location $SourceDir
                try {
                    if (Test-Path $WinTar) { & $WinTar -czf $OutputFile * }
                    else { & tar --force-local -czf $OutputFile * }
                }
                finally { Pop-Location }
                if ($LASTEXITCODE -ne 0) { throw "tar failed for $OutputFile (exit $LASTEXITCODE)" }
            } else {
                # Fallback to zip (Windows without tar)
                Compress-Archive -Path "$SourceDir/*" -DestinationPath $OutputFile
            }
        }
    } else {
        # Windows: use zip
        Compress-Archive -Path "$SourceDir/*" -DestinationPath $OutputFile
    }
}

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
    $DshTgz = Get-ChildItem -Path $DshPluginDir -Filter "novaunity-client-plugin-dsh-*.tgz" |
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

# SHA-256 checksums for every archive this run produces (Publish/SHA256SUMS).
# Trust chain for the binaries: open source + companion .pdb symbols + verify
# the build yourself — see README "发布物校验与可审计性".
$ChecksumFile = Join-Path $OutputRoot "SHA256SUMS"
if (Test-Path $ChecksumFile) { Remove-Item $ChecksumFile -Force }

# Process each platform
foreach ($TargetPlatform in $Platforms) {
    Write-Host "`nProcessing platform: $TargetPlatform" -ForegroundColor Green

    $PlatformDir = Join-Path $VersionDir $TargetPlatform

    # Clean previous output
    if (Test-Path $PlatformDir) {
        Remove-Item -Path $PlatformDir -Recurse -Force
    }

    # Create directory structure
    $CliComponentDir = Join-Path $PlatformDir "unity_use_cli_skill"
    $McpComponentDir = Join-Path $PlatformDir "unity_use_mcp"
    $PackageDir = Join-Path $PlatformDir "unity_use_package"

    # 1. Publish CLI (binary + SKILL.md + reference docs) — component script owns the internal layout
    & (Join-Path $ScriptDir "UnityUseCli/publish.ps1") -Platform $TargetPlatform -OutputDir $CliComponentDir

    # 2. Publish MCP Server (binary + MCP SKILL.md) — component script owns the internal layout
    & (Join-Path $ScriptDir "UnityMcpServer/publish.ps1") -Platform $TargetPlatform -OutputDir $McpComponentDir

    # 3. Copy Unity Package
    Copy-Directory -Source $UnityPackageDir -Destination $PackageDir
    # Remove T4 template files (only needed for code generation, not at runtime)
    Get-ChildItem -Path $PackageDir -Filter "*.tt" -Recurse | Remove-Item -Force

    # 4. Copy ScriptLanguage.md, CSharpCompatibility.md, UserManual.md and LICENSE to platform root
    # ScriptLanguage 以目录形态分发（章节文件与 script_ref 工具同一份源）
    # 注意：本脚本里仓库根是 $ScriptDir（$RepoRoot 是组件脚本 UnityUseCli/publish.ps1 的惯例名，
    # 此前照抄导致 Join-Path 收到 null 直接中断发布，2026-10-12 修复）
    Copy-Item -Path (Join-Path $ScriptDir "Docs/Embedded/script_ref") -Destination (Join-Path $PlatformDir "ScriptLanguage") -Recurse -Force
    Copy-Item -Path $CSharpCompatibilityFile -Destination (Join-Path $PlatformDir "CSharpCompatibility.md") -Force
    Copy-Item -Path (Join-Path $ScriptDir "Docs/Limitations.md") -Destination (Join-Path $PlatformDir "Limitations.md") -Force
    Copy-Item -Path $UserManualFile -Destination (Join-Path $PlatformDir "UserManual.md") -Force
    Copy-Item -Path $LicenseFile -Destination (Join-Path $PlatformDir "LICENSE") -Force
    Copy-Item -Path (Join-Path $ScriptDir "THIRD-PARTY-NOTICES.md") -Destination (Join-Path $PlatformDir "THIRD-PARTY-NOTICES.md") -Force

    # 4b. 发布布局链接重写：UserManual 的相对链接按仓库布局书写，发布布局不同
    #     （script_ref 以 ScriptLanguage/ 扁平目录分发；包目录为小写 unity_use_package/
    #     且 Docs/ 随包自带；ARCHITECTURE.md 是贡献者文档不随发布——其文档地图条目剥除）。
    #     只改发布副本，仓库源文件不动。编码显式 BOM-less UTF8 读写
    #     （Windows PowerShell 5.1 的 Set-Content 默认 ANSI，会弄坏中文）
    $UserManualPublished = Join-Path $PlatformDir "UserManual.md"
    $um = [System.IO.File]::ReadAllText($UserManualPublished)
    $um = $um.Replace('../UnityUsePackage/Docs/', 'unity_use_package/Docs/')
    $um = $um.Replace('Embedded/script_ref/', 'ScriptLanguage/')
    $lmPath = Join-Path $PlatformDir "Limitations.md"
    $lm = [System.IO.File]::ReadAllText($lmPath)
    $lm = $lm.Replace('Embedded/script_ref/', 'ScriptLanguage/')
    [System.IO.File]::WriteAllText($lmPath, $lm, [System.Text.UTF8Encoding]::new($false))
    $um = $um.Replace('../NovaUnityUseSkill/Template/SKILL.md', 'unity_use_cli_skill/SKILL.md')
    $um = $um.Replace("- [架构设计](ARCHITECTURE.md) - 系统架构说明`n", "")
    [System.IO.File]::WriteAllText($UserManualPublished, $um, [System.Text.UTF8Encoding]::new($false))

    # 5. Copy IDE plugins (JetBrains only, VSCode provided as VSIX below)
    $JetBrainsDir = Join-Path $ScriptDir "IdePlugins/JetBrains"
    if (Test-Path $JetBrainsDir) {
        Copy-Directory -Source $JetBrainsDir -Destination (Join-Path $PlatformDir "IdePlugins/JetBrains")
    }

    # 6. Copy VSIX (built once before the loop, no source code)
    if ($VsixOutputPath) {
        $VscodeOutDir = Join-Path $PlatformDir "IdePlugins/VSCode"
        New-Item -ItemType Directory -Path $VscodeOutDir -Force | Out-Null
        Copy-Item -Path $VsixOutputPath -Destination (Join-Path $VscodeOutDir (Split-Path $VsixOutputPath -Leaf)) -Force
    }

    # 7. Copy the dsh-plugin tarball to the platform root (built once before
    #    the loop; single self-describing file — no wrapper directory needed).
    #    Install with: dsh plugin --profile <name> add <platform-dir>/<tgz>
    if ($DshTgzPath) {
        Copy-Item -Path $DshTgzPath -Destination (Join-Path $PlatformDir (Split-Path $DshTgzPath -Leaf)) -Force
    }

    # 8. Copy to Latest directory
    $LatestPlatformDir = Join-Path $LatestDir $TargetPlatform
    Copy-Directory -Source $PlatformDir -Destination $LatestPlatformDir

    # 9. Compress（Linux/macOS 用 .tar.gz 保留可执行权限）
    $ext = if ($TargetPlatform -like "linux-*" -or $TargetPlatform -like "osx-*") { ".tar.gz" } else { ".zip" }
    $ZipFile = Join-Path $OutputRoot "NovaUnityUse_${Version}_${TargetPlatform}$ext"
    Compress-Output -SourceDir $PlatformDir -OutputFile $ZipFile -TargetPlatform $TargetPlatform

    # 10. Record the archive checksum
    $ArchiveHash = (Get-FileHash -Algorithm SHA256 -Path $ZipFile).Hash.ToLower()
    Add-Content -Path $ChecksumFile -Value "$ArchiveHash  NovaUnityUse_${Version}_${TargetPlatform}$ext"

    Write-Host "Done: $TargetPlatform" -ForegroundColor Green
}

Write-Host "`n========================================" -ForegroundColor Cyan
Write-Host "Publish completed!" -ForegroundColor Cyan
Write-Host "Output directory: $VersionDir" -ForegroundColor Cyan
Write-Host "Latest directory: $LatestDir" -ForegroundColor Cyan

if ($Platform -eq "all") {
    Write-Host "Generated packages:" -ForegroundColor Cyan
    foreach ($TargetPlatform in $Platforms) {
        $ext = if ($TargetPlatform -like "linux-*" -or $TargetPlatform -like "osx-*") { ".tar.gz" } else { ".zip" }
        $file = Join-Path $OutputRoot "NovaUnityUse_${Version}_${TargetPlatform}$ext"
        if (Test-Path $file) {
            $Size = (Get-Item $file).Length / 1MB
            Write-Host "  - NovaUnityUse_${Version}_${TargetPlatform}$ext ($([math]::Round($Size, 2)) MB)" -ForegroundColor White
        }
    }
} else {
    $ext = if ($Platform -like "linux-*" -or $Platform -like "osx-*") { ".tar.gz" } else { ".zip" }
    $file = Join-Path $OutputRoot "NovaUnityUse_${Version}_${Platform}$ext"
    if (Test-Path $file) {
        $Size = (Get-Item $file).Length / 1MB
        Write-Host "Generated package: NovaUnityUse_${Version}_${Platform}$ext ($([math]::Round($Size, 2)) MB)" -ForegroundColor Cyan
    }
}

Write-Host "========================================" -ForegroundColor Cyan
