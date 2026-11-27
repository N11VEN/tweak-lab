# Launch TWEAK LAB Desktop Application (.NET 8 WPF)
# Automatically points DOTNET_ROOT to user-local .dotnet if installed via dotnet-install.ps1.
$ErrorActionPreference = "Stop"

$userDotnet = Join-Path $env:USERPROFILE ".dotnet"
if (Test-Path (Join-Path $userDotnet "dotnet.exe")) {
    $env:DOTNET_ROOT = $userDotnet
    $env:PATH = "$userDotnet;$env:PATH"
}

$exePath = "c:\caustomtwiker\app\TweakLab.App\bin\Release\net8.0-windows\TweakLab.App.exe"
if (-not (Test-Path $exePath)) {
    throw "Application binary not found at $exePath. Build first with: dotnet build c:\caustomtwiker\app\TweakLab.sln -c Release"
}

Start-Process -FilePath $exePath
