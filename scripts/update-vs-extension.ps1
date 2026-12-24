#Requires -Version 7
[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [switch]$NoBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Vsix = Join-Path $RepoRoot "src\Installers\Vs2026\Installer\src\AiDevHelpers.Installers.Vs2026.Installer.vsix"
$BuildScript = Join-Path $PSScriptRoot "build-vs-extension-vsix.ps1"
$vswhere = "C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe"

if (-not $NoBuild) {
    & $BuildScript -Configuration $Configuration
}
if (-not (Test-Path -LiteralPath $Vsix)) {
    throw "VSIX package not found at $Vsix. Build it first or omit -NoBuild."
}
if (-not (Test-Path -LiteralPath $vswhere)) {
    throw "vswhere.exe not found at $vswhere."
}

# Visual Studio must be closed first (its extension files are locked). Refuse rather than stop it; close it from its window or
# with ide_kill_instance, which saves first.
$running = @(Get-Process -Name devenv -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    throw "Visual Studio is running (pid $($running.Id -join ', ')). Close it first: from its window, or ide_kill_instance (saves first). Do not use taskkill."
}

$instances = @(& $vswhere -all -prerelease -format json | ConvertFrom-Json | Where-Object {
    [version]($_.installationVersion -replace '-.*$') -ge [version]"18.0"
})
if ($instances.Count -eq 0) {
    Write-Warning "No Visual Studio 18 instances were found; the VSIX was built but not installed."
    return
}

# One VsixInstaller run with no /instanceIds: its dialog lists every compatible Visual Studio product with a checkbox
# each, so all VS 18 instances (stable and preview) are offered together. Separate runs per instance hand off to the
# first one and list a single product.
$installer = $instances |
    ForEach-Object { Join-Path $_.installationPath "Common7\IDE\VsixInstaller.exe" } |
    Where-Object { Test-Path -LiteralPath $_ } |
    Select-Object -First 1
if (-not $installer) {
    throw "VsixInstaller.exe was not found in any Visual Studio 18 instance."
}

# The installer refuses a VSIX whose version is already installed (exit 1001), so remove the old copy from each instance
# first. An instance without the extension returns a non-zero code here, which is fine.
$extensionId = "AiDevHelpers.Installers.Vs2026.Installer.A2CE85F0-DEB4-4524-93AE-7854F1FC31FB"
foreach ($instance in $instances) {
    $remover = Join-Path $instance.installationPath "Common7\IDE\VsixInstaller.exe"
    if (Test-Path -LiteralPath $remover) {
        $removal = Start-Process -FilePath $remover -ArgumentList @("/quiet", "/instanceIds:$($instance.instanceId)", "/uninstall:$extensionId") -PassThru
        $removal.WaitForExit()
    }
}

# Headless: one VsixInstaller run, quiet, naming every VS 18 instance by id. No dialog to tick.
$ids = ($instances | ForEach-Object { $_.instanceId }) -join ","
Write-Host "Installing the AiDevHelpers IDE Bridge into $($instances.Count) Visual Studio 18 instance(s), quietly..." -ForegroundColor Cyan
$process = Start-Process -FilePath $installer -ArgumentList @("/quiet", "/instanceIds:$ids", "`"$Vsix`"") -PassThru
$null = $process.Handle
$process.WaitForExit()
if ($process.ExitCode -ne 0) {
    throw "VsixInstaller exited with code $($process.ExitCode)."
}
