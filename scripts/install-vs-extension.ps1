#Requires -Version 7
<#
Installs the prebuilt AiDevHelpers IDE Bridge VSIX into every Visual Studio 18 instance. This is the packaged counterpart of
update-vs-extension.ps1, which builds from the repo; this one ships next to the VSIX and builds nothing. The tray runs it with
pwsh -File as the signed-in user (not through scripthelper). Visual Studio must be closed: refuse rather than stop it.
#>
[CmdletBinding()]
param(
    [string]$Vsix = (Join-Path $PSScriptRoot 'extensions\AiDevHelpers.Installers.Vs2026.Installer.vsix'),
    # Comma-separated instance ids to install into; empty means every Visual Studio 18 instance.
    [string]$InstanceIds = '',
    # No VsixInstaller window (the setup wizard already asked which instances).
    [switch]$Quiet,
    # Install and Reinstall remove the installed copy first, then install. Repair keeps the installed copy and installs over it, so an
    # extension that is already at the packaged version is left as it is (VsixInstaller refuses it with exit 1001).
    [ValidateSet('Install', 'Reinstall', 'Repair')]
    [string]$Mode = 'Install'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $Vsix)) { throw "VSIX not found at $Vsix." }
if (-not (Test-Path -LiteralPath $vswhere)) { throw "vswhere.exe not found at $vswhere." }

$running = @(Get-Process -Name devenv -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) { throw "Visual Studio is running (pid $($running.Id -join ', ')). Close it first." }

$instances = @(& $vswhere -all -prerelease -format json | ConvertFrom-Json | Where-Object {
    [version]($_.installationVersion -replace '-.*$') -ge [version]'18.0'
})
if ($InstanceIds) {
    $wanted = @($InstanceIds -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $instances = @($instances | Where-Object { $wanted -contains $_.instanceId })
}
if ($instances.Count -eq 0) { throw 'No Visual Studio 18 instances were found.' }

$installer = $instances |
    ForEach-Object { Join-Path $_.installationPath 'Common7\IDE\VsixInstaller.exe' } |
    Where-Object { Test-Path -LiteralPath $_ } |
    Select-Object -First 1
if (-not $installer) { throw 'VsixInstaller.exe was not found in any Visual Studio 18 instance.' }

# The installer refuses a VSIX whose version is already installed (exit 1001), so remove the old copy first. An instance without the
# extension returns a non-zero code here, which is fine.
$extensionId = 'AiDevHelpers.Installers.Vs2026.Installer.A2CE85F0-DEB4-4524-93AE-7854F1FC31FB'
foreach ($instance in $instances) {
    if ($Mode -eq 'Repair') { break }
    $remover = Join-Path $instance.installationPath 'Common7\IDE\VsixInstaller.exe'
    if (Test-Path -LiteralPath $remover) {
        # Not Start-Process -Wait: that also waits for every process the installer leaves running, which hung Setup.
        $removal = Start-Process -FilePath $remover -ArgumentList @('/quiet', "/instanceIds:$($instance.instanceId)", "/uninstall:$extensionId") -PassThru
        $removal.WaitForExit()
    }
}

$ids = ($instances | ForEach-Object { $_.instanceId }) -join ','
$installArgs = @("/instanceIds:$ids", "`"$Vsix`"")
$startOptions = @{}
if ($Quiet) {
    $installArgs = @('/quiet') + $installArgs
    $startOptions.WindowStyle = 'Hidden'
}
$process = Start-Process -FilePath $installer -ArgumentList $installArgs -PassThru @startOptions
# Read the handle before the process ends, or ExitCode comes back empty.
$null = $process.Handle
$process.WaitForExit()
# Exit 1001 means this version is already installed. For Repair that is the answer, not a failure.
if ($Mode -eq 'Repair' -and $process.ExitCode -eq 1001) {
    Write-Output "The AiDevHelpers IDE Bridge is already up to date in $($instances.Count) Visual Studio 18 instance(s)."
    exit 0
}
if ($process.ExitCode -ne 0) { throw "VsixInstaller exited with code $($process.ExitCode)." }
$verb = switch ($Mode) { 'Reinstall' { 'Reinstalled' } 'Repair' { 'Repaired' } default { 'Installed' } }
Write-Output "$verb the AiDevHelpers IDE Bridge into $($instances.Count) Visual Studio 18 instance(s)."

