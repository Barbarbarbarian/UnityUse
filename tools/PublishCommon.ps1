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
        [string]$OutputDir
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

    & dotnet $PublishArgs

    if ($LASTEXITCODE -ne 0) {
        throw "Publish failed: $ProjectPath ($Runtime)"
    }
}
