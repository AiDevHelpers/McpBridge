# Removes the AiDevHelpers Host service and its files under %ProgramFiles%\AiDevHelpers (unit 3). Runs elevated and checks its own SHA-256
# against scripts/service-uninstall.sha256 first, like service-install.ps1. Leaves %ProgramData% alone: logs and approvals stay.
param([switch]$WritePin, [switch]$RemoveLogonSettings)

$self = Join-Path $PSScriptRoot 'service-uninstall.ps1'
$pinFile = Join-Path $PSScriptRoot 'service-uninstall.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Write-Error 'No pin file. Review the script, then run it with -WritePin.'; exit 4 }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Write-Error "service-uninstall.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin."; exit 4 }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error 'refused: removing the service needs an elevated shell.'
    exit 1
}

function Write-ActionResult([bool]$Ok, [string]$Message) {
    try {
        $base = if ($env:ProgramData) { $env:ProgramData } else { 'C:\ProgramData' }
        $dir = Join-Path $base 'AiDevHelpers\tray'
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        [pscustomobject]@{ action = 'uninstall'; ok = $Ok; message = $Message; at = (Get-Date).ToUniversalTime().ToString('o') } |
            ConvertTo-Json | Set-Content -LiteralPath (Join-Path $dir 'last-action.json') -Encoding utf8
    }
    catch { Write-Warning "could not write the result file: $_" }
}

$serviceName = 'AiDevHelpers'
if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    & sc.exe stop $serviceName | Out-Null
    Start-Sleep -Seconds 3
    & sc.exe delete $serviceName | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-ActionResult $false "sc.exe delete failed with $LASTEXITCODE."; Write-Error "sc.exe delete failed with $LASTEXITCODE."; exit 5 }
}

# The tray and MCP.Http run from this folder; their files cannot be removed while they run. Stop them first.
# Stop a process the graceful way: ask a window to close, wait a grace period, and force-stop only what is still running. Every stop is logged.
$script:StopLogPath = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'AiDevHelpers\logs\process-stops.log'
function Write-StopLog {
    param([string]$Action, [string]$Reason)
    $caller = (Get-PSCallStack | Select-Object -Skip 2 -First 1).Command
    if (-not $caller) { $caller = 'script' }
    $line = '{0} {1} | reason: {2} | caller: {3}' -f [DateTime]::UtcNow.ToString('o'), $Action, $Reason, $caller
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $script:StopLogPath) | Out-Null
    Add-Content -LiteralPath $script:StopLogPath -Value $line -Encoding UTF8
}
function Stop-AiDevProcess {
    param([Parameter(Mandatory)][System.Diagnostics.Process[]]$Process, [Parameter(Mandatory)][string]$Reason, [int]$GraceSeconds = 10)
    $running = @($Process | Where-Object { -not $_.HasExited })
    if ($running.Count -eq 0) { return }
    foreach ($p in $running) {
        Write-StopLog -Action "close process $($p.Id) $($p.ProcessName)" -Reason $Reason
        if ($p.MainWindowHandle -ne [IntPtr]::Zero) { [void]$p.CloseMainWindow() }
    }
    $deadline = [DateTime]::UtcNow.AddSeconds($GraceSeconds)
    foreach ($p in $running) {
        $left = [int][Math]::Max(0, ($deadline - [DateTime]::UtcNow).TotalMilliseconds)
        [void]$p.WaitForExit($left)
    }
    foreach ($p in $running) {
        if (-not $p.HasExited) {
            Write-StopLog -Action "force stop process $($p.Id) $($p.ProcessName) (still running after $GraceSeconds s)" -Reason $Reason
            try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { }
        }
    }
}
$stale = @(Get-Process -Name 'AiDevHelpers.Tray', 'AiDevHelpers.MCP.Http' -ErrorAction SilentlyContinue)
if ($stale.Count -gt 0) { Stop-AiDevProcess -Process $stale -Reason 'uninstall: their files must be free to remove' }

$target = Join-Path $env:ProgramFiles 'AiDevHelpers'

# The per-user Run value for the user this script runs as: the Run key is no longer a logon starter, but an old install may have left it.
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'AiDevHelpers' -ErrorAction SilentlyContinue

# The logon settings (TrayAtLogon in HKCU, BrokerAtLogon in HKLM) are removed only by a real uninstall, which passes
# -RemoveLogonSettings. A reinstall runs this script without it and keeps both values. Other users' TrayAtLogon values remain.
function Remove-LogonSettings {
    param([string]$HkcuKey = 'HKCU:\Software\AiDevHelpers', [string]$HklmKey = 'HKLM:\SOFTWARE\AiDevHelpers')
    foreach ($item in @(@{ Key = $HkcuKey; Name = 'TrayAtLogon' }, @{ Key = $HklmKey; Name = 'BrokerAtLogon' })) {
        if (Test-Path -LiteralPath $item.Key) { Remove-ItemProperty -LiteralPath $item.Key -Name $item.Name -ErrorAction SilentlyContinue }
    }
}

# A running broker keeps its logon mode until it exits, and it runs from the folder this script removes. Stop it first, the way stop-broker.ps1 does.
function Stop-BrokerForUninstall {
    $dataRoot = Join-Path $env:ProgramData 'AiDevHelpers\script-helper'
    $stop = Join-Path $dataRoot 'broker.stop'
    if (-not (Test-Path -LiteralPath (Join-Path $dataRoot 'broker-heartbeat.json'))) { return }
    Set-Content -LiteralPath $stop -Value 'stop' -Encoding ascii
    $deadline = (Get-Date).AddSeconds(15)
    while ((Test-Path -LiteralPath $stop) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
    if (Test-Path -LiteralPath $stop) {
        Remove-Item -LiteralPath $stop -Force -ErrorAction SilentlyContinue
        Write-Warning 'The broker did not stop within 15 seconds; it stays until logoff.'
    }
}

if ($RemoveLogonSettings) {
    Stop-BrokerForUninstall
    Remove-LogonSettings
}

# The folder goes on the machine PATH so scripthelper and aidev-db run by name. Only administrators can write the folder.
function Get-PathValue([string]$Value, [string]$Folder, [switch]$Remove) {
    $parts = @($Value -split ';' | Where-Object { $_ -and $_.TrimEnd('\') -ne $Folder.TrimEnd('\') })
    if (-not $Remove) { $parts += $Folder }
    $parts -join ';'
}
function Set-MachinePath([string]$Folder, [switch]$Remove) {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Control\Session Manager\Environment', $true)
    try {
        # Read unexpanded and written back as ExpandString, so entries such as %SystemRoot% stay variables.
        $current = [string]$key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        $new = Get-PathValue $current $Folder -Remove:$Remove
        if ($new -ne $current) { $key.SetValue('Path', $new, [Microsoft.Win32.RegistryValueKind]::ExpandString) }
    }
    finally { $key.Close() }
    # Clearing a variable that does not exist tells running programs the environment changed.
    [Environment]::SetEnvironmentVariable('AiDevHelpersPathChanged', $null, 'Machine')
}
Set-MachinePath $target -Remove
if (Test-Path -LiteralPath $target) {
    # A file still open in this folder cannot be deleted until it closes.
    Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction SilentlyContinue
    $left = @(Get-ChildItem -LiteralPath $target -Recurse -Force -File -ErrorAction SilentlyContinue)
    if ($left.Count -gt 0) {
        $partial = "uninstalled $serviceName; $($left.Count) file(s) in $target are in use and remain: delete the folder after they exit."
        Write-ActionResult $true $partial
        Write-Output $partial
        exit 0
    }

    Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction SilentlyContinue
}

Write-ActionResult $true "uninstalled $serviceName; $target removed."
Write-Output "uninstalled $serviceName; $target removed."
exit 0
