<#
.SYNOPSIS
    Nova Unity MCP publish and package script

.DESCRIPTION
    Publish Nova Unity MCP project as distributable format, including CLI, MCP Server and Unity Package.

.PARAMETER Version
    Version number in X.Y.Z format (e.g. 1.0.0), optional.
    Falls back to the version defined in Directory.Build.props if omitted.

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

# Version source priority: -Version parameter > Directory.Build.props
if (-not $Version) {
    $buildProps = Join-Path $PSScriptRoot "Directory.Build.props"
    if (Test-Path $buildProps) {
        $xml = [xml](Get-Content $buildProps)
        $Version = $xml.Project.PropertyGroup.Version
    }
}

# Validate version format (allow optional v prefix)
$verRegex = [regex]'v?\d+\.\d+\.\d+'
if ($verRegex.IsMatch($Version)) {
    $Version = $Version -replace '^v', ''
} else {
    Write-Error "Invalid version format: '$Version', expected X.Y.Z (e.g. 1.0.0) or vX.Y.Z. Provide -Version or define <Version> in Directory.Build.props."
    exit 1
}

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
        [string]$OutputFile
    )

    Write-Host "Compressing: $OutputFile" -ForegroundColor Yellow

    if (Test-Path $OutputFile) {
        Remove-Item -Path $OutputFile -Force
    }

    # Cross-platform compression - compress contents of SourceDir, not the dir itself
    if ($IsLinux -or $IsMacOS) {
        # Prefer zip command
        if (Get-Command "zip" -ErrorAction SilentlyContinue) {
            Push-Location $SourceDir
            try {
                & zip -r -q $OutputFile .
            }
            finally {
                Pop-Location
            }
        } else {
            # Fallback to Compress-Archive
            Compress-Archive -Path "$SourceDir/*" -DestinationPath $OutputFile
        }
    } else {
        # Windows uses Compress-Archive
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

    # 11. Compress
    $ZipFile = Join-Path $OutputRoot "NovaUnityUse_${Version}_${TargetPlatform}.zip"
    Compress-Output -SourceDir $PlatformDir -OutputFile $ZipFile

    Write-Host "Done: $TargetPlatform" -ForegroundColor Green
}

Write-Host "`n========================================" -ForegroundColor Cyan
Write-Host "Publish completed!" -ForegroundColor Cyan
Write-Host "Output directory: $VersionDir" -ForegroundColor Cyan
Write-Host "Latest directory: $LatestDir" -ForegroundColor Cyan

if ($Platform -eq "all") {
    Write-Host "Generated zip files:" -ForegroundColor Cyan
    foreach ($TargetPlatform in $Platforms) {
        $ZipFile = Join-Path $OutputRoot "NovaUnityUse_${Version}_${TargetPlatform}.zip"
        if (Test-Path $ZipFile) {
            $Size = (Get-Item $ZipFile).Length / 1MB
            Write-Host "  - NovaUnityUse_${Version}_${TargetPlatform}.zip ($([math]::Round($Size, 2)) MB)" -ForegroundColor White
        }
    }
} else {
    $ZipFile = Join-Path $OutputRoot "NovaUnityUse_${Version}_${Platform}.zip"
    if (Test-Path $ZipFile) {
        $Size = (Get-Item $ZipFile).Length / 1MB
        Write-Host "Generated zip file: NovaUnityUse_${Version}_${Platform}.zip ($([math]::Round($Size, 2)) MB)" -ForegroundColor Cyan
    }
}

Write-Host "========================================" -ForegroundColor Cyan
