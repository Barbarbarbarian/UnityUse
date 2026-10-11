# UnityUse Skill 发布脚本
# 用法: ./publish.ps1 [-Platform <platform>]
# 默认平台: win-x64

param(
    [string]$Platform = "win-x64"
)

$ErrorActionPreference = "Stop"

$PSScriptRoot 

# 路径定义 (使用嵌套 Join-Path 兼容 Windows PowerShell 5.1)
$RepoRoot = Split-Path $PSScriptRoot
$SkillRoot = $PSScriptRoot
$TemplateDir = Join-Path $SkillRoot "Template"
$PlatformDir = Join-Path (Join-Path $SkillRoot "Publish") $Platform
$UnityUseDir = Join-Path $PlatformDir "unity-use"
$BinDir = Join-Path $UnityUseDir "bin"
$ReferenceDir = Join-Path $UnityUseDir "references"
$CliProjectDir = Join-Path $RepoRoot "UnityUseCli"

Write-Host "=== UnityUse Skill Publisher ===" -ForegroundColor Cyan
Write-Host "Platform: $Platform" -ForegroundColor Gray
Write-Host ""

# 1. 创建发布目录
Write-Host "Step 1: Creating publish directories..." -ForegroundColor Yellow
if (Test-Path $PlatformDir) {
    Remove-Item -Recurse -Force $PlatformDir
}
New-Item -ItemType Directory -Force -Path $PlatformDir | Out-Null
New-Item -ItemType Directory -Force -Path $BinDir | Out-Null
New-Item -ItemType Directory -Force -Path $ReferenceDir | Out-Null

# 2. 复制 Template 目录内容
Write-Host "Step 2: Copying template files..." -ForegroundColor Yellow
Copy-Item -Path "$TemplateDir\*" -Destination $UnityUseDir -Recurse -Force

# 3. 发布 UnityUseCli
Write-Host "Step 3: Publishing UnityUseCli..." -ForegroundColor Yellow
Push-Location $CliProjectDir
dotnet publish -c Release -r $Platform -o $BinDir

# 4. 复制参考文档（SKILL.md 的文档地图引用全部六份，缺一会断链接）
Write-Host "Step 4: Copying reference docs..." -ForegroundColor Yellow
$ReferenceDocs = @(
    "CSharpCompatibility.md",
    "KnownGotchas.md",
    "ToolsDetail.md",
    "VerificationPatterns.md",
    "RuntimePlayer.md"
)
foreach ($doc in $ReferenceDocs) {
    $src = Join-Path (Join-Path $RepoRoot "Docs") $doc
    if (Test-Path $src) {
        Copy-Item -Path $src -Destination $ReferenceDir -Force
        Write-Host "  Copied $doc" -ForegroundColor Gray
    } else {
        Write-Host "  Warning: $doc not found at $src" -ForegroundColor Red
    }
}

# 嵌入文档目录整树（工具章节 = 二进制内嵌内容的同一份源文件）
foreach ($dir in @("uis_ref", "script_ref", "workflow")) {
    $srcDir = Join-Path (Join-Path $RepoRoot "Docs/Embedded") $dir
    if (Test-Path $srcDir) {
        Copy-Item -Path $srcDir -Destination $ReferenceDir -Recurse -Force
        Write-Host "  Copied $dir/ (section files)" -ForegroundColor Gray
    }
}

# 5. 完成
Write-Host "" -ForegroundColor Green
Write-Host "=== Publish completed! ===" -ForegroundColor Green
Write-Host "Output directory: $UnityUseDir" -ForegroundColor Cyan
Write-Host "" -ForegroundColor Green
Write-Host "Contents:" -ForegroundColor White
Write-Host "  - SKILL.md" -ForegroundColor Gray
Write-Host "  - bin/UnityUse.exe (and dependencies)" -ForegroundColor Gray
Write-Host "  - references/ (CSharpCompatibility / KnownGotchas / ToolsDetail / VerificationPatterns / RuntimePlayer + script_ref/ uis_ref/ workflow/ section dirs)" -ForegroundColor Gray