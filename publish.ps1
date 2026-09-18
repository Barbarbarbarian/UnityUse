<#
.SYNOPSIS
    Nova Unity MCP publish and package script

.DESCRIPTION
    Publish Nova Unity MCP project as distributable format, including CLI, MCP Server and Unity Package.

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

# Project root directory
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$OutputRoot = Join-Path $ScriptDir "Publish"
$VersionDir = Join-Path $OutputRoot "NovaUnityUse_$Version"

# Source file paths
$CliProject = Join-Path $ScriptDir "UnityUseCli/UnityUseCli.csproj"
$McpProject = Join-Path $ScriptDir "UnityMcpServer/UnityMcpServer.csproj"
$CliSkillFile = Join-Path $ScriptDir "NovaUnityUseSkill/Template/SKILL.md"
$McpSkillFile = Join-Path $ScriptDir "NovaUnityMcpSkill/SKILL.md"
$ScriptLanguageFile = Join-Path $ScriptDir "Docs/ScriptLanguage.md"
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

function Publish-Project {
    param(
        [string]$ProjectPath,
        [string]$OutputDir,
        [string]$Runtime
    )

    Write-Host "Publishing: $ProjectPath -> $Runtime" -ForegroundColor Yellow

    $PublishArgs = @(
        "publish",
        $ProjectPath,
        "--configuration", "Release",
        "--runtime", $Runtime,
        "--self-contained", "true",
        "--output", $OutputDir,
        "/p:PublishSingleFile=true",
        "/p:IncludeNativeLibrariesForSelfExtract=true",
        "/p:DebugType=none",
        "/p:DebugSymbols=false"
    )

    & dotnet $PublishArgs

    if ($LASTEXITCODE -ne 0) {
        throw "Publish failed: $ProjectPath ($Runtime)"
    }

    # Clean up debug symbol files
    Get-ChildItem -Path $OutputDir -Include "*.pdb", "*.dbg" -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force
}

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
            # Mark binaries as executable in the archive
            $null = (& tar --version 2>&1)
        } elseif (Get-Command "tar" -ErrorAction SilentlyContinue) {
            # Windows with tar (no --mode support); permissions set manually on target after extract
            Push-Location $SourceDir
            try {
                & tar -czf $OutputFile *
            }
            finally {
                Pop-Location
            }
        } else {
            # Fallback to zip (Windows without tar)
            Compress-Archive -Path "$SourceDir/*" -DestinationPath $OutputFile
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

# Process each platform
foreach ($TargetPlatform in $Platforms) {
    Write-Host "`nProcessing platform: $TargetPlatform" -ForegroundColor Green

    $PlatformDir = Join-Path $VersionDir $TargetPlatform

    # Clean previous output
    if (Test-Path $PlatformDir) {
        Remove-Item -Path $PlatformDir -Recurse -Force
    }

    # Create directory structure
    $CliBinDir = Join-Path $PlatformDir "unity_use_cli_skill/bin"
    $CliReferencesDir = Join-Path $PlatformDir "unity_use_cli_skill/references"
    $McpBinDir = Join-Path $PlatformDir "unity_use_mcp"
    $McpSkillDir = Join-Path $PlatformDir "unity_use_mcp/unity_use_mcp_skill"
    $PackageDir = Join-Path $PlatformDir "unity_use_package"

    # 1. Publish CLI
    Publish-Project -ProjectPath $CliProject -OutputDir $CliBinDir -Runtime $TargetPlatform

    # 2. Publish MCP Server
    Publish-Project -ProjectPath $McpProject -OutputDir $McpBinDir -Runtime $TargetPlatform

    # 3. Copy CLI SKILL
    New-Item -ItemType Directory -Path (Split-Path $CliSkillFile -Parent) -Force | Out-Null
    Copy-Item -Path $CliSkillFile -Destination (Join-Path $PlatformDir "unity_use_cli_skill/SKILL.md") -Force

    # 4. Copy ScriptLanguage.md and CSharpCompatibility.md to CLI references
    New-Item -ItemType Directory -Path $CliReferencesDir -Force | Out-Null
    Copy-Item -Path $ScriptLanguageFile -Destination (Join-Path $CliReferencesDir "ScriptLanguage.md") -Force
    Copy-Item -Path $CSharpCompatibilityFile -Destination (Join-Path $CliReferencesDir "CSharpCompatibility.md") -Force

    # 5. Copy Unity Package
    Copy-Directory -Source $UnityPackageDir -Destination $PackageDir
    # Remove T4 template files (only needed for code generation, not at runtime)
    Get-ChildItem -Path $PackageDir -Filter "*.tt" -Recurse | Remove-Item -Force

    # 6. Copy MCP SKILL
    New-Item -ItemType Directory -Path $McpSkillDir -Force | Out-Null
    Copy-Item -Path $McpSkillFile -Destination (Join-Path $McpSkillDir "SKILL.md") -Force

    # 7. Copy ScriptLanguage.md, CSharpCompatibility.md, UserManual.md and LICENSE to platform root
    Copy-Item -Path $ScriptLanguageFile -Destination (Join-Path $PlatformDir "ScriptLanguage.md") -Force
    Copy-Item -Path $CSharpCompatibilityFile -Destination (Join-Path $PlatformDir "CSharpCompatibility.md") -Force
    Copy-Item -Path $UserManualFile -Destination (Join-Path $PlatformDir "UserManual.md") -Force
    Copy-Item -Path $LicenseFile -Destination (Join-Path $PlatformDir "LICENSE") -Force

    # 8. Copy IDE plugins (JetBrains only, VSCode provided as VSIX below)
    $JetBrainsDir = Join-Path $ScriptDir "IdePlugins/JetBrains"
    if (Test-Path $JetBrainsDir) {
        Copy-Directory -Source $JetBrainsDir -Destination (Join-Path $PlatformDir "IdePlugins/JetBrains")
    }

    # 9. Copy VSIX (built once before the loop, no source code)
    if ($VsixOutputPath) {
        $VscodeOutDir = Join-Path $PlatformDir "IdePlugins/VSCode"
        New-Item -ItemType Directory -Path $VscodeOutDir -Force | Out-Null
        Copy-Item -Path $VsixOutputPath -Destination (Join-Path $VscodeOutDir (Split-Path $VsixOutputPath -Leaf)) -Force
    }

    # 10. Copy to Latest directory
    $LatestPlatformDir = Join-Path $LatestDir $TargetPlatform
    Copy-Directory -Source $PlatformDir -Destination $LatestPlatformDir

    # 11. Compress（Linux/macOS 用 .tar.gz 保留可执行权限）
    $ext = if ($TargetPlatform -like "linux-*" -or $TargetPlatform -like "osx-*") { ".tar.gz" } else { ".zip" }
    $ZipFile = Join-Path $OutputRoot "NovaUnityUse_${Version}_${TargetPlatform}$ext"
    Compress-Output -SourceDir $PlatformDir -OutputFile $ZipFile -TargetPlatform $TargetPlatform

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
