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
    $libFile = Join-Path $PSScriptRoot 'lib\stop-process.ps1'
    $libPin = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'lib\stop-process.sha256') -Raw).Trim()
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $libFile).Hash -ne $libPin) { throw 'lib\stop-process.ps1 does not match its pin. Review the change, then re-pin.' }
    . (Join-Path $PSScriptRoot 'lib\stop-process.ps1')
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
