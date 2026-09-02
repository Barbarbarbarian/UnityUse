# Headless test host project bootstrap (idempotent, safe to re-run).
# - Creates tools/HeadlessTestProject via `Unity -createProject` if missing
#   (lets Unity itself generate a valid ProjectSettings set; first run ~1-2 min)
# - Creates the package junction Packages/unity_use_package -> <repo>/UnityUsePackage
#   (junctions cannot be committed; this script recreates them on any machine)
# - Ensures com.unity.test-framework is in the manifest (required for test assemblies
#   to compile under UNITY_INCLUDE_TESTS)

param(
    [string]$UnityPath
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path "$PSScriptRoot\..\..").Path
$HostProject = Join-Path $RepoRoot "tools\HeadlessTestProject"
$PackageDir = Join-Path $RepoRoot "UnityUsePackage"
$Junction = Join-Path $HostProject "Packages\unity_use_package"

function Find-UnityEditor {
    param([string]$Explicit)

    if ($Explicit) {
        if (-not (Test-Path $Explicit)) {
            throw "UnityPath '$Explicit' does not exist."
        }
        return $Explicit
    }

    $hub = "C:\Program Files\Unity\Hub\Editor"
    if (Test-Path $hub) {
        # Prefer the newest 2022.3 LTS installed via Hub; fall back to the newest 20xx
        $candidates = Get-ChildItem $hub -Directory |
            Where-Object { Test-Path (Join-Path $_.FullName "Editor\Unity.exe") } |
            Sort-Object Name -Descending
        $preferred = $candidates | Where-Object { $_.Name -like "2022.3*" } | Select-Object -First 1
        if (-not $preferred) { $preferred = $candidates | Select-Object -First 1 }
        if ($preferred) {
            return (Join-Path $preferred.FullName "Editor\Unity.exe")
        }
    }
    throw "Unity editor not found under '$hub'. Pass -UnityPath <path to Unity.exe> explicitly."
}

$Unity = Find-UnityEditor $UnityPath
Write-Host "[setup] Unity: $Unity"

# 1. Create the host project if it does not exist yet
if (-not (Test-Path (Join-Path $HostProject "ProjectSettings\ProjectSettings.asset"))) {
    Write-Host "[setup] Creating host project at $HostProject (one-time, may take a minute)..."
    $log = Join-Path $RepoRoot "Temp\headless-createproject.log"
    New-Item -ItemType Directory -Force -Path (Split-Path $log -Parent) | Out-Null
    # Unity.exe is a GUI-subsystem binary: PowerShell `&` does NOT wait for it.
    # Start-Process -Wait is the reliable way to get its exit code.
    $proc = Start-Process -FilePath $Unity `
        -ArgumentList "-batchmode -quit -createProject `"$HostProject`" -logFile `"$log`"" `
        -Wait -PassThru
    if ($proc.ExitCode -ne 0) {
        Write-Host "[setup] createProject failed (exit $($proc.ExitCode)). Log: $log"
        Get-Content $log -Tail 30 -ErrorAction SilentlyContinue | Write-Host
        exit 1
    }
    Write-Host "[setup] Host project created."
}
else {
    Write-Host "[setup] Host project already exists."
}

# 2. Package junction (recreated if missing; git never sees through it)
if (Test-Path $Junction) {
    Write-Host "[setup] Package junction already present."
}
else {
    New-Item -ItemType Directory -Force -Path (Split-Path $Junction -Parent) | Out-Null
    New-Item -ItemType Junction -Path $Junction -Target $PackageDir | Out-Null
    Write-Host "[setup] Junction created: $Junction -> $PackageDir"
}

# 3. Ensure package dependencies the minimal template does not include.
#    - com.unity.test-framework: required for test assemblies to compile (UNITY_INCLUDE_TESTS)
#    - com.unity.ugui: InputCommands uses UnityEngine.EventSystems; the Runtime asmdef relies on
#      ugui's autoReferenced assembly. Also declared in UnityUsePackage/package.json, but the
#      host manifest guarantees it regardless of how the package is mounted.
$manifestPath = Join-Path $HostProject "Packages\manifest.json"
$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
$changed = $false
foreach ($dep in @(@{ name = "com.unity.test-framework"; version = "1.1.33" },
                   @{ name = "com.unity.ugui"; version = "1.0.0" })) {
    if (-not ($manifest.dependencies.PSObject.Properties.Name -contains $dep.name)) {
        $manifest.dependencies | Add-Member -NotePropertyName $dep.name -NotePropertyValue $dep.version
        $changed = $true
        Write-Host "[setup] Added $($dep.name) to manifest.json."
    }
}
if ($changed) {
    $manifest | ConvertTo-Json -Depth 10 | Set-Content $manifestPath -Encoding UTF8
}

Write-Host "[setup] Done."
exit 0
