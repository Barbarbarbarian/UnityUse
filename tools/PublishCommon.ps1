<#
.SYNOPSIS
    Shared dotnet publish helper for the per-component publish scripts.

.DESCRIPTION
    Dot-source this file and call Invoke-DotNetPublish. This is the single shared
    definition of the release publish settings (Release, self-contained,
    single-file) used by UnityMcpServer/publish.ps1 and UnityUseCli/publish.ps1.
    The assembly version always comes from Directory.Build.props — never stamped here.

    Debug symbols ship as companion .pdb files (2026-10-29, auditability decision):
    the artifacts are IL — decompilable regardless — and the pdb gives auditors
    line-accurate mapping back to the public source, plus file/line info in
    runtime stack traces while the pdb sits next to the exe. Deletable without
    affecting function. ContinuousIntegrationBuild=true normalizes embedded
    source paths (no local machine paths leak; byte-reproducible friendly).
#>

function Invoke-DotNetPublish {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ProjectPath,

        [Parameter(Mandatory = $true)]
        [string]$Runtime,

        [Parameter(Mandatory = $true)]
        [string]$OutputDir,

        # Isolated build root (orchestrated multi-platform publishes): redirects
        # this project's AND its P2P references' obj/bin into a private tree, so
        # concurrent publishes of the same csproj never share the RID-specific
        # obj/project.assets.json or the shared UnityUseCore bin (both race when
        # the in-tree ritual below runs concurrently). A fresh tree per run keeps
        # the clean-rebuild guarantee (no stale pdb/dll generation pairs), so the
        # restore/clean ritual is skipped in this mode.
        [Parameter(Mandatory = $false)]
        [string]$ArtifactsPath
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
        "/p:DebugType=portable",
        "/p:ContinuousIntegrationBuild=true"
    )

    if ($ArtifactsPath) {
        if (Test-Path $ArtifactsPath) { Remove-Item -Path $ArtifactsPath -Recurse -Force }
        $PublishArgs += @("--artifacts-path", $ArtifactsPath)
    } else {
        # 干净重编防线（2026-10-29 审计复核发现）：多轮 publish 属性交错（如 DebugType
        # none→portable 实验）时，MSBuild 增量会让 bundle 内 dll 取新一轮、而旁边 pdb 沿用
        # 旧一轮的"未变不重拷"——产生 pdb/dll 的 GUID 代际错配。clean 应用项目（带 RID，
        # 先 restore 出匹配资产图，否则 NETSDK1047）与共享库 UnityUseCore（错配源头在它的
        # bin）。clean 失败不致命——publish 本身仍有硬检查。
        & dotnet restore $ProjectPath --runtime $Runtime | Out-Null
        & dotnet clean $ProjectPath --configuration Release --runtime $Runtime | Out-Null
        $CoreProject = Join-Path $PSScriptRoot "../UnityUseCore/UnityUseCore.csproj"
        if (Test-Path $CoreProject) { & dotnet clean $CoreProject --configuration Release | Out-Null }
    }

    & dotnet $PublishArgs

    if ($LASTEXITCODE -ne 0) {
        throw "Publish failed: $ProjectPath ($Runtime)"
    }
}
