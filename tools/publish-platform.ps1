<#
.SYNOPSIS
    Publish and assemble ONE platform tree (extracted from repo-root publish.ps1
    so the per-platform pipeline can run as an isolated Start-Job process).

.DESCRIPTION
    Runs the full per-platform pipeline for a single RID: component publishes
    (CLI + MCP Server, build-isolated via -ArtifactsPath so concurrent
    platform jobs never share obj/bin — the legacy shared-tree restore/clean
    ritual races when run concurrently), Unity package + docs + IDE plugins +
    VSIX + dsh tarball copies, UserManual/Limitations link rewrites, the
    UnityUse_Latest mirror, and archive compression.

    Checksums are NOT written here: the orchestrator hashes every archive in
    canonical platform order after all platform jobs complete, so
    Publish/SHA256SUMS stays deterministic regardless of completion order.
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$ScriptDir,

    [Parameter(Mandatory = $true)]
    [string]$TargetPlatform,

    [Parameter(Mandatory = $true)]
    [string]$Version,

    [Parameter(Mandatory = $true)]
    [string]$VersionDir,

    [Parameter(Mandatory = $true)]
    [string]$LatestDir,

    [Parameter(Mandatory = $true)]
    [string]$OutputRoot,

    [Parameter(Mandatory = $false)]
    [string]$VsixOutputPath,

    [Parameter(Mandatory = $false)]
    [string]$DshTgzPath,

    [Parameter(Mandatory = $true)]
    [string]$ArtifactsRoot
)

$ErrorActionPreference = "Stop"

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

Write-Host "`nProcessing platform: $TargetPlatform" -ForegroundColor Green

$PlatformDir = Join-Path $VersionDir $TargetPlatform

# Clean previous output
if (Test-Path $PlatformDir) {
    Remove-Item -Path $PlatformDir -Recurse -Force
}

# Create directory structure
$CliComponentDir = Join-Path $PlatformDir "unity-use"
$McpComponentDir = Join-Path $PlatformDir "unity_use_mcp"
$PackageDir = Join-Path $PlatformDir "unity_use_package"

# 1. Publish CLI (binary + SKILL.md + reference docs) — component script owns the internal layout.
#    Build isolated per platform+component: concurrent dotnet publishes of the same
#    csproj race on the shared obj/project.assets.json (RID-specific restore graph)
#    and on dotnet clean of the shared UnityUseCore bin — --artifacts-path gives each
#    job a private obj/bin tree (project + P2P references), which is also the
#    clean-rebuild guarantee (fresh tree every run, no stale pdb/dll generations).
& (Join-Path $ScriptDir "UnityUseCli/publish.ps1") -Platform $TargetPlatform -OutputDir $CliComponentDir `
    -ArtifactsPath (Join-Path $ArtifactsRoot "cli")

# 2. Publish MCP Server (binary + MCP SKILL.md) — component script owns the internal layout
& (Join-Path $ScriptDir "UnityMcpServer/publish.ps1") -Platform $TargetPlatform -OutputDir $McpComponentDir `
    -ArtifactsPath (Join-Path $ArtifactsRoot "mcp")

# 3. Copy Unity Package
Copy-Directory -Source (Join-Path $ScriptDir "UnityUsePackage") -Destination $PackageDir
# Remove T4 template files (only needed for code generation, not at runtime)
Get-ChildItem -Path $PackageDir -Filter "*.tt" -Recurse | Remove-Item -Force

# 3b. Bundle the package as a zip inside the CLI skill dir: the bundled SKILL.md's
#     "Package Install" section teaches the agent to install/refresh the package into a
#     project's Packages/ from this zip (first install: extract; update: delete old dir,
#     extract fresh). Zipped AFTER the .tt strip so the bundled copy is content-identical
#     to the shipped unity_use_package/ dir in the same archive. Fixed file name under
#     assets/ — the Agent Skills standard's home for bundled static resources; SKILL.md
#     references it by path and the version lives in the bundled package.json.
#     ZipFile.CreateFromDirectory (NOT Compress-Archive): the inner zip travels inside
#     the osx/linux archives and gets extracted there — Compress-Archive writes entries
#     with backslash separators (caught in the 2026-12-07 inspection run: 7z listed
#     'Addons\create_dropdown.ucmd'), which strict extractors (Python zipfile) flatten
#     into literal 'Addons\xxx' filenames instead of a directory tree. The .NET API
#     normalizes to spec-required forward slashes. includeBaseDirectory=$false keeps
#     package.json at the zip root, matching the SKILL.md extraction layout.
$SkillAssetsDir = Join-Path $CliComponentDir "assets"
New-Item -ItemType Directory -Path $SkillAssetsDir -Force | Out-Null
$SkillPackageZip = Join-Path $SkillAssetsDir "unity_use_package.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($PackageDir, $SkillPackageZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

# 4. Copy ScriptLanguage.md, CSharpCompatibility.md, UserManual.md and LICENSE to platform root
# ScriptLanguage 以目录形态分发（章节文件与 script_ref 工具同一份源）
# 注意：本脚本里仓库根是 $ScriptDir（$RepoRoot 是组件脚本 UnityUseCli/publish.ps1 的惯例名，
# 此前照抄导致 Join-Path 收到 null 直接中断发布，2026-10-12 修复）
Copy-Item -Path (Join-Path $ScriptDir "Docs/Embedded/script_ref") -Destination (Join-Path $PlatformDir "ScriptLanguage") -Recurse -Force
Copy-Item -Path (Join-Path $ScriptDir "Docs/CSharpCompatibility.md") -Destination (Join-Path $PlatformDir "CSharpCompatibility.md") -Force
Copy-Item -Path (Join-Path $ScriptDir "Docs/Limitations.md") -Destination (Join-Path $PlatformDir "Limitations.md") -Force
Copy-Item -Path (Join-Path $ScriptDir "Docs/UserManual.md") -Destination (Join-Path $PlatformDir "UserManual.md") -Force
Copy-Item -Path (Join-Path $ScriptDir "Docs/UserManual.zh-CN.md") -Destination (Join-Path $PlatformDir "UserManual.zh-CN.md") -Force
Copy-Item -Path (Join-Path $ScriptDir "LICENSE") -Destination (Join-Path $PlatformDir "LICENSE") -Force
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
$um = $um.Replace('../UnityUseSkill/Template/SKILL.md', 'unity-use/SKILL.md')
$um = $um.Replace('../UnityUseSkill/Template/references/install.md', 'unity-use/references/install.md')
$um = $um.Replace("- [架构设计](ARCHITECTURE.md) - 系统架构说明`n", "")
[System.IO.File]::WriteAllText($UserManualPublished, $um, [System.Text.UTF8Encoding]::new($false))

# 4c. 中文版手册（UserManual.zh-CN.md）同规则重写发布副本
$UserManualZhPublished = Join-Path $PlatformDir "UserManual.zh-CN.md"
if (Test-Path $UserManualZhPublished) {
    $umzh = [System.IO.File]::ReadAllText($UserManualZhPublished)
    $umzh = $umzh.Replace('../UnityUsePackage/Docs/', 'unity_use_package/Docs/')
    $umzh = $umzh.Replace('Embedded/script_ref/', 'ScriptLanguage/')
    $umzh = $umzh.Replace('../UnityUseSkill/Template/SKILL.md', 'unity-use/SKILL.md')
    $umzh = $umzh.Replace('../UnityUseSkill/Template/references/install.md', 'unity-use/references/install.md')
    $umzh = $umzh.Replace("- [架构设计](ARCHITECTURE.md) - 系统架构说明`n", "")
    [System.IO.File]::WriteAllText($UserManualZhPublished, $umzh, [System.Text.UTF8Encoding]::new($false))
}

# 5. Copy IDE plugins (JetBrains only, VSCode provided as VSIX below)
$JetBrainsDir = Join-Path $ScriptDir "IdePlugins/JetBrains"
if (Test-Path $JetBrainsDir) {
    Copy-Directory -Source $JetBrainsDir -Destination (Join-Path $PlatformDir "IdePlugins/JetBrains")
}

# 6. Copy VSIX (built once by the orchestrator before the jobs spawn, no source code)
if ($VsixOutputPath) {
    $VscodeOutDir = Join-Path $PlatformDir "IdePlugins/VSCode"
    New-Item -ItemType Directory -Path $VscodeOutDir -Force | Out-Null
    Copy-Item -Path $VsixOutputPath -Destination (Join-Path $VscodeOutDir (Split-Path $VsixOutputPath -Leaf)) -Force
}

# 7. Copy the dsh-plugin tarball to the platform root (built once by the orchestrator;
#    single self-describing file — no wrapper directory needed).
#    Install with: dsh plugin --profile <name> add <platform-dir>/<tgz>
if ($DshTgzPath) {
    Copy-Item -Path $DshTgzPath -Destination (Join-Path $PlatformDir (Split-Path $DshTgzPath -Leaf)) -Force
}

# 8. Copy to Latest directory
$LatestPlatformDir = Join-Path $LatestDir $TargetPlatform
Copy-Directory -Source $PlatformDir -Destination $LatestPlatformDir

# 9. Compress（Linux/macOS 用 .tar.gz；Windows 用 zip）
$ext = if ($TargetPlatform -like "linux-*" -or $TargetPlatform -like "osx-*") { ".tar.gz" } else { ".zip" }
$ZipFile = Join-Path $OutputRoot "UnityUse_${Version}_${TargetPlatform}$ext"
Compress-Output -SourceDir $PlatformDir -OutputFile $ZipFile -TargetPlatform $TargetPlatform

if ($TargetPlatform -like "linux-*" -or $TargetPlatform -like "osx-*") {
    # Windows NTFS 无 unix 权限位：bsdtar 直包的条目是 dirs 0777 / files 0666（发布
    # 二进制无执行位，unix 上解包即 permission denied）。System32 bsdtar 不支持创建
    # 侧 --mode（2026-12-07 实测）——用 python tarfile 流式重写归一并归一化模式：
    # dirs 0755、发布二进制（UnityUse / UnityMcpServer）0755、其余文件 0644。
    python (Join-Path $ScriptDir "tools/fix-tar-modes.py") $ZipFile
    if ($LASTEXITCODE -ne 0) { throw "tar mode normalization failed for $ZipFile (exit $LASTEXITCODE)" }
}

# 10. Standalone skill archive (hub-upload unit): the complete unity-use/ dir
#     (SKILL.md + bin + references + assets) with the base directory included,
#     so extraction yields the ready-to-register skill folder. Built entry-by-
#     entry (not ZipFile.CreateFromDirectory): unix skill bundles carry the
#     platform binary in bin/ - Python ZipFile / CreateFromDirectory 默认不写
#     unix 权限属性，unix 上解出的二进制不可执行——这里显式设 ExternalAttributes
#     （bin/UnityUse 0755，其余 0644）。Fixed file name under assets/ — the
#     Agent Skills standard's home for bundled static resources; SKILL.md
#     references it by path and the version lives in the bundled package.json.
$SkillZip = Join-Path $OutputRoot "UnityUse_skill_${Version}_${TargetPlatform}.zip"
if (Test-Path $SkillZip) { Remove-Item $SkillZip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$srcRoot = Join-Path $PlatformDir "unity-use"
$archiveFs = [System.IO.File]::Open($SkillZip, [System.IO.FileMode]::Create)
$archive = New-Object System.IO.Compression.ZipArchive($archiveFs, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    Get-ChildItem -Path $srcRoot -Recurse -File | ForEach-Object {
        $rel = $_.FullName.Substring($srcRoot.Length).Replace('\', '/').TrimStart('/')
        $entry = $archive.CreateEntry("unity-use/$rel", [System.IO.Compression.CompressionLevel]::Optimal)
        # bin/UnityUse → 0755 (493)；其余 0644 (420)；external_attr = mode << 16
        $entry.ExternalAttributes = if ($rel -eq 'bin/UnityUse') { (493 -shl 16) } else { (420 -shl 16) }
        $entryStream = $entry.Open()
        $fileStream = [System.IO.File]::OpenRead($_.FullName)
        try { $fileStream.CopyTo($entryStream) } finally { $fileStream.Dispose(); $entryStream.Dispose() }
    }
} finally { $archive.Dispose(); $archiveFs.Dispose() }
Write-Host "Skill bundle: $SkillZip" -ForegroundColor DarkGray

Write-Host "Done: $TargetPlatform" -ForegroundColor Green
