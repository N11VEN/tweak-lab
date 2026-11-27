# PROJECT: TWEAK LAB — Atomic Self-Updater (Preserves User Snapshots, History, Settings, Runs)
param(
    [Parameter(Mandatory = $true)][string]$ZipPath,
    [Parameter(Mandatory = $true)][string]$TargetDir,
    [int]$WaitPid = 0
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $ZipPath)) {
    throw "Update archive not found: $ZipPath"
}

if ($WaitPid -gt 0) {
    for ($i = 0; $i -lt 60; $i++) {
        $proc = Get-Process -Id $WaitPid -ErrorAction SilentlyContinue
        if (-not $proc) { break }
        Start-Sleep -Milliseconds 500
    }
}

$staging = Join-Path $env:TEMP ("TweakLab_UpdateStaging_" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $staging | Out-Null

try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::ExtractToDirectory($ZipPath, $staging)

    # Preserve user runtime state across updates
    $preserveRelativePrefixes = @(
        "safety_engine\state",
        "benchmark_lab\runs"
    )
    $preserveFiles = @(
        "settings.json"
    )

    $allFiles = Get-ChildItem -Path $staging -Recurse -File
    foreach ($srcFile in $allFiles) {
        $rel = $srcFile.FullName.Substring($staging.Length).TrimStart('\', '/')
        $skip = $false

        foreach ($prefix in $preserveRelativePrefixes) {
            if ($rel.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                $skip = $true
                break
            }
        }
        if (-not $skip) {
            foreach ($pf in $preserveFiles) {
                if ($rel.Equals($pf, [System.StringComparison]::OrdinalIgnoreCase)) {
                    $skip = $true
                    break
                }
            }
        }
        if (-not $skip -and $rel -like "database\tweaklab.sqlite*") {
            $skip = $true
        }

        if (-not $skip) {
            $destPath = Join-Path $TargetDir $rel
            $destDir  = Split-Path -Parent $destPath
            if (-not (Test-Path $destDir)) {
                New-Item -ItemType Directory -Force -Path $destDir | Out-Null
            }
            Copy-Item -Path $srcFile.FullName -Destination $destPath -Force
        }
    }

    $exePath = Join-Path $TargetDir "TweakLab.App.exe"
    if (Test-Path $exePath) {
        Start-Process -FilePath $exePath
    }
}
finally {
    if (Test-Path $staging) { Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue }
    if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force -ErrorAction SilentlyContinue }
}
