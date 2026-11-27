# PROJECT: TWEAK LAB — Build TweakLab.SafetyCore.dll (Zero Warnings, .NET 4.x / .NET 8 portable source)
$ErrorActionPreference = "Stop"

$cscPath = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $cscPath)) {
    throw "C# compiler not found at $cscPath"
}

$srcFile = "c:\caustomtwiker\safety_engine\src\TweakLab.SafetyCore.cs"
$binDir  = "c:\caustomtwiker\safety_engine\bin"
$outDll  = Join-Path $binDir "TweakLab.SafetyCore.dll"

if (-not (Test-Path $binDir)) { New-Item -ItemType Directory -Force -Path $binDir | Out-Null }

$args = @(
    "/nologo",
    "/target:library",
    "/optimize+",
    "/warn:4",
    "/warnaserror",
    "/out:`"$outDll`"",
    "`"$srcFile`""
)

$psi = [System.Diagnostics.ProcessStartInfo]::new($cscPath, ($args -join " "))
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError  = $true
$psi.UseShellExecute        = $false
$psi.CreateNoWindow         = $true
$proc = [System.Diagnostics.Process]::Start($psi)
$stdout = $proc.StandardOutput.ReadToEnd()
$stderr = $proc.StandardError.ReadToEnd()
$proc.WaitForExit()

if ($stdout) { Write-Output $stdout.Trim() }
if ($stderr) { Write-Output $stderr.Trim() }
if ($proc.ExitCode -ne 0) {
    throw "csc.exe failed with exit code $($proc.ExitCode)"
}

Write-Output "Built $outDll successfully."
exit 0
