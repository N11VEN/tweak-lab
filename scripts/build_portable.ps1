# PROJECT: TWEAK LAB — Build Self-Contained Portable Windows x64 Distribution + ZIP + OTA Manifest
param(
    [string]$Version = "1.0.0",
    [string]$RepoSlug = "N11VEN/tweak-lab",
    [string]$ReleaseNotes = "TWEAK LAB Portable v1.0.0 (Windows 11 21H2-26H2+ x64): 134 твика, Safety Engine, Benchmark Lab, полная русская локализация, переключатель безопасного/боевого режима и OTA-обновления."
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path $PSScriptRoot -Parent
$dotnetExe = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
if (-not (Test-Path $dotnetExe)) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $dotnetExe = $cmd.Source } else { throw "dotnet SDK not found." }
}

$distDir = Join-Path $repoRoot "dist\TweakLab-Portable"
if (Test-Path $distDir) {
    Remove-Item $distDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $distDir | Out-Null

$appProj = Join-Path $repoRoot "app\TweakLab.App\TweakLab.App.csproj"
Write-Output "Publishing self-contained win-x64 WPF bundle to $distDir ..."
& $dotnetExe publish $appProj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    --no-restore `
    --disable-build-servers `
    -p:UseSharedCompilation=false `
    -m:1 `
    -o $distDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

# Copy clean database catalog & schema (never copy local tweaklab.sqlite or settings.json)
$dbDest = Join-Path $distDir "database"
New-Item -ItemType Directory -Force -Path $dbDest | Out-Null
Copy-Item (Join-Path $repoRoot "database\schema.sql") $dbDest -Force
Copy-Item (Join-Path $repoRoot "database\tweaks_catalog.json") $dbDest -Force
Copy-Item (Join-Path $repoRoot "database\audit_stage3.json") $dbDest -Force

# Copy Benchmark Lab scripts, collectors, and profiles (without historical runs)
$blSrc  = Join-Path $repoRoot "benchmark_lab"
$blDest = Join-Path $distDir "benchmark_lab"
New-Item -ItemType Directory -Force -Path $blDest | Out-Null
Copy-Item (Join-Path $blSrc "Invoke-BenchmarkCycle.ps1") $blDest -Force
Copy-Item (Join-Path $blSrc "Compare-BenchmarkRuns.ps1") $blDest -Force
Copy-Item (Join-Path $blSrc "collectors") $blDest -Recurse -Force
Copy-Item (Join-Path $blSrc "profiles") $blDest -Recurse -Force
New-Item -ItemType Directory -Force -Path (Join-Path $blDest "runs") | Out-Null

# Copy Safety Engine PowerShell module & binary (without personal runtime state)
$seSrc  = Join-Path $repoRoot "safety_engine"
$seDest = Join-Path $distDir "safety_engine"
New-Item -ItemType Directory -Force -Path (Join-Path $seDest "bin") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $seDest "state") | Out-Null
Copy-Item (Join-Path $seSrc "TweakLab.SafetyEngine.psm1") $seDest -Force
Copy-Item (Join-Path $seSrc "bin\TweakLab.SafetyCore.dll") (Join-Path $seDest "bin") -Force

# Copy self-updater script for OTA updates
Copy-Item (Join-Path $repoRoot "scripts\Update-TweakLab.ps1") (Join-Path $distDir "Update-TweakLab.ps1") -Force

# Create double-click portable launchers
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

$runBat = @"
@echo off
cd /d "%~dp0"
start "" "%~dp0TweakLab.App.exe"
"@
[System.IO.File]::WriteAllText((Join-Path $distDir "Run-TweakLab.bat"), $runBat, [System.Text.Encoding]::ASCII)

$runAdminBat = @"
@echo off
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~dp0TweakLab.App.exe' -Verb RunAs"
"@
[System.IO.File]::WriteAllText((Join-Path $distDir "Run-TweakLab-Admin.bat"), $runAdminBat, [System.Text.Encoding]::ASCII)

$readmePortable = @"
TWEAK LAB — Portable Edition (Windows 11 x64 Self-Contained)
==============================================================

1. Не требует установки .NET 8 Runtime на другом компьютере.
2. Папку можно скопировать в любое место (Desktop, D:\Tools, USB-флешку).
3. По умолчанию приложение всегда запускается в SAFE SIMULATION MODE
   (безопасный режим без изменения реестра, служб или задач).

Запуск:
- Run-TweakLab.bat       — обычный запуск (стартует в безопасной симуляции).
- Run-TweakLab-Admin.bat — запуск от имени администратора (для применения твиков к ОС).

Переключение режима прямо в окне программы:
- В верхней панели, на экране «Панель управления» и в разделе «Настройки» есть кнопка
  «Включить боевой режим» (с подтверждением) и кнопка «Запуск от имени админа», которая
  перезапускает программу с правами UAC и сразу активирует боевой режим.

Все резервные снимки сохраняются в: safety_engine\state\snapshots\
Журнал изменений:                    safety_engine\state\change_history.jsonl
База SQLite (создаётся при старте):  database\tweaklab.sqlite
"@
[System.IO.File]::WriteAllText((Join-Path $distDir "README-PORTABLE.txt"), $readmePortable, $utf8NoBom)

# Package ZIP archive + SHA256SUMS + OTA update-manifest.json
$distRoot   = Split-Path $distDir -Parent
$zipName    = "TweakLab-Portable-v$Version-win-x64.zip"
$zipPath    = Join-Path $distRoot $zipName
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $distDir,
    $zipPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)

$sha256 = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$sumsPath = Join-Path $distRoot "SHA256SUMS.txt"
[System.IO.File]::WriteAllText($sumsPath, "$sha256  $zipName`r`n", $utf8NoBom)

$manifestObj = [ordered]@{
    version           = $Version
    published_at_utc  = (Get-Date).ToUniversalTime().ToString("o")
    download_url      = "https://github.com/$RepoSlug/releases/download/v$Version/$zipName"
    sha256            = $sha256
    release_notes     = $ReleaseNotes
    min_windows_build = 22000
}
$manifestPath = Join-Path $distRoot "update-manifest.json"
[System.IO.File]::WriteAllText($manifestPath, ($manifestObj | ConvertTo-Json -Depth 4), $utf8NoBom)

Write-Output "Portable package built cleanly at: $distDir"
Write-Output "Portable ZIP: $zipPath (SHA-256: $sha256)"
Write-Output "OTA Manifest: $manifestPath"
exit 0
