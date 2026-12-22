# One-time bootstrap: replaces the installed program files with a Debug package from artifacts\package, so the Host trusts the dev key.
# Runs elevated. It checks its own SHA-256 against scripts/bootstrap-debug-install.sha256 before it does anything, and
# refuses to copy unless the package has manifest.json.sig. Stops and restarts the AiDevHelpers service.
param([switch]$WritePin, [string]$PackageDir)

$LogFile = 'F:\scratch\bootstrap-debug-install.log'
function Write-Log([string]$Message) {
    $line = '{0:o} {1}' -f (Get-Date), $Message
    Add-Content -LiteralPath $LogFile -Value $line -Encoding utf8 -ErrorAction SilentlyContinue
}

$self = Join-Path $PSScriptRoot 'bootstrap-debug-install.ps1'
$pinFile = Join-Path $PSScriptRoot 'bootstrap-debug-install.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }

try {
    if (-not (Test-Path -LiteralPath $pinFile)) { throw 'No pin file. Review the script, then run it with -WritePin.' }
    $pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
    if ($pinned -ne $actual) { throw "bootstrap-debug-install.ps1 hash $actual does not match the pin $pinned." }

    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'refused: bootstrap needs an elevated shell.'
    }

    if (-not $PackageDir) { throw 'refused: pass -PackageDir <folder with the signed package>.' }
    $source = (Resolve-Path -LiteralPath $PackageDir).Path
    if (-not (Test-Path -LiteralPath (Join-Path $source 'manifest.json.sig'))) { throw "refused: no signed package in $source" }
    $target = Join-Path $env:ProgramFiles 'AiDevHelpers'
    $service = Get-Service -Name AiDevHelpers -ErrorAction Stop
    Write-Log "start: source=$source target=$target service=$($service.Status)"

    Stop-Service -Name AiDevHelpers -Force
    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
    Write-Log 'service stopped'
    # The tray and the MCP shim can be running from the install folder and hold files open; stop them so the copy can replace them.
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
    foreach ($name in 'AiDevHelpers.Tray', 'AiDevHelpers.MCP.Shim', 'AiDevHelpers.MCP.Http') {
        Get-Process -Name $name -ErrorAction SilentlyContinue | ForEach-Object {
            Write-Log "stopping $($_.ProcessName) pid $($_.Id) path $($_.Path)"
            Stop-AiDevProcess -Process $_ -Reason 'debug install replaces the files'
        }
    }
    Start-Sleep -Seconds 3
    $failed = 0
    Get-ChildItem -LiteralPath $source -Recurse -File | ForEach-Object {
        $destination = Join-Path $target $_.FullName.Substring($source.Length).TrimStart('\')
        try {
            New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
            Copy-Item -LiteralPath $_.FullName -Destination $destination -Force -ErrorAction Stop
        }
        catch {
            $failed++
            Write-Log "copy failed: $destination : $($_.Exception.Message)"
        }
    }
    Write-Log "copy done: $failed failed"
    if ($failed -gt 0) { throw "$failed file(s) could not be copied; see $LogFile" }
    # service-repair.ps1 copies back whatever differs from the repair copy, so it must hold the files just installed. Only
    # Administrators and SYSTEM may write there, because repair runs elevated and copies from it (as in service-install.ps1).
    $repairRoot = Join-Path $env:ProgramData 'AiDevHelpers\repair'
    if (Test-Path -LiteralPath $repairRoot) { Remove-Item -LiteralPath $repairRoot -Recurse -Force -ErrorAction Stop }
    New-Item -ItemType Directory -Path $repairRoot | Out-Null
    $repairAcl = Get-Acl -LiteralPath $repairRoot
    $repairAcl.SetAccessRuleProtection($true, $false)
    foreach ($sid in @('S-1-5-32-544', 'S-1-5-18')) {
        $repairAcl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new((New-Object System.Security.Principal.SecurityIdentifier $sid), 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
    }
    $repairAcl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new((New-Object System.Security.Principal.SecurityIdentifier 'S-1-5-32-545'), 'ReadAndExecute', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
    Set-Acl -LiteralPath $repairRoot -AclObject $repairAcl -ErrorAction Stop
    Copy-Item -Path (Join-Path $source '*') -Destination $repairRoot -Recurse -Force -ErrorAction Stop
    Write-Log "repair copy refreshed: $repairRoot"
    Start-Service -Name AiDevHelpers
    $service.WaitForStatus('Running', [TimeSpan]::FromSeconds(60))
    Write-Log "bootstrapped: $source -> $target; service $($service.Status)"
    Write-Output "bootstrapped: $source -> $target; service $($service.Status)"
    exit 0
}
catch {
    Write-Log "FAILED: $($_.Exception.Message) at $($_.InvocationInfo.ScriptLineNumber)"
    Write-Error $_
    # Bring the service back so a failed copy does not leave it stopped.
    try { Start-Service -Name AiDevHelpers -ErrorAction Stop; Write-Log 'service restarted after failure' } catch { Write-Log "service restart failed: $($_.Exception.Message)" }
    Read-Host 'Failed. Press Enter to close'
    exit 1
}
