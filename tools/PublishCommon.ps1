<#
.SYNOPSIS
    Shared dotnet publish helper for the per-component publish scripts.

.DESCRIPTION
    Dot-source this file and call Invoke-DotNetPublish. This is the single shared
    definition of the release publish settings (Release, self-contained,
    single-file, no debug symbols) used by UnityMcpServer/publish.ps1 and
    UnityUseCli/publish.ps1. The assembly version always comes from
    Directory.Build.props — never stamped here.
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
