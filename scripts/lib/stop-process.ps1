# One stop method for the PowerShell scripts. A process gets a chance to close itself (its main window, or a
# graceful stop for a service) and is force-stopped only if it is still running after the grace period. Every stop
# is appended to the same log the C# ProcessStopper writes, with the reason and the calling script or function.

$script:StopLogPath = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'AiDevHelpers\logs\process-stops.log'

function Write-StopLog {
    param([string]$Action, [string]$Reason)
    $caller = (Get-PSCallStack | Select-Object -Skip 2 -First 1).Command
    if (-not $caller) { $caller = 'script' }
    $line = '{0} {1} | reason: {2} | caller: {3}' -f [DateTime]::UtcNow.ToString('o'), $Action, $Reason, $caller
    $dir = Split-Path -Parent $script:StopLogPath
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Add-Content -LiteralPath $script:StopLogPath -Value $line -Encoding UTF8
}

function Stop-AiDevProcess {
    param(
        [Parameter(Mandatory)][System.Diagnostics.Process[]]$Process,
        [Parameter(Mandatory)][string]$Reason,
        [int]$GraceSeconds = 10
    )
    $running = @($Process | Where-Object { -not $_.HasExited })
    if ($running.Count -eq 0) { return }

    foreach ($p in $running) {
        Write-StopLog -Action "close process $($p.Id) $($p.ProcessName)" -Reason $Reason
        # Ask a window to close itself; a process with no window is left for the grace period below.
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

function Stop-AiDevService {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Reason,
        [int]$TimeoutSeconds = 60
    )
    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if (-not $service -or $service.Status -eq 'Stopped') { return }
    Write-StopLog -Action "stop service $Name" -Reason $Reason
    # A plain stop goes through the service control manager, so the service shuts itself down. Never forced.
    Stop-Service -Name $Name -ErrorAction SilentlyContinue
    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds($TimeoutSeconds))
}