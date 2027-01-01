# Installs the AiDevHelpers Host service (LocalSystem) and its files under %ProgramFiles%\AiDevHelpers (unit 3 of docs/plans/2026-11-26-tray-service.md).
# Runs elevated, so it checks its own SHA-256 against scripts/service-install.sha256 before it does anything. A changed script
# refuses until a reviewed change is pinned with -WritePin. Pass -SourceFolder with the published Host and MCP.Http files.
param(
    [string]$SourceFolder,
    [switch]$WritePin
)

$self = Join-Path $PSScriptRoot 'service-install.ps1'
$pinFile = Join-Path $PSScriptRoot 'service-install.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Write-Error 'No pin file. Review the script, then run it with -WritePin.'; exit 4 }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Write-Error "service-install.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin."; exit 4 }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error 'refused: installing the service needs an elevated shell.'
    exit 1
}

if (-not $SourceFolder -or -not (Test-Path -LiteralPath (Join-Path $SourceFolder 'AiDevHelpers.Host.exe'))) {
    Write-Error 'refused: -SourceFolder must hold AiDevHelpers.Host.exe and AiDevHelpers.MCP.Http.exe.'
    exit 2
}

$serviceName = 'AiDevHelpers'
# An existing service is updated in place: it keeps its registration and its grant, and its files are replaced below.
$existing = Get-Service -Name $serviceName -ErrorAction SilentlyContinue

$target = Join-Path $env:ProgramFiles 'AiDevHelpers'
if (Test-Path -LiteralPath $target) {
    # The folder must be admin-owned: a user-owned folder could be replaced after install.
    $owner = (Get-Acl -LiteralPath $target).Owner
    if ($owner -notmatch 'Administrators|SYSTEM|TrustedInstaller') {
        Write-Error "refused: $target exists and is owned by $owner, not an administrator."
        exit 3
    }
}
else {
    New-Item -ItemType Directory -Path $target | Out-Null
}

# Only Administrators and SYSTEM may write; users may read and run.
$acl = Get-Acl -LiteralPath $target
$acl.SetAccessRuleProtection($true, $false)
foreach ($sid in @('S-1-5-32-544', 'S-1-5-18')) {
    $account = (New-Object System.Security.Principal.SecurityIdentifier $sid)
    $acl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new($account, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
}
$acl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new((New-Object System.Security.Principal.SecurityIdentifier 'S-1-5-32-545'), 'ReadAndExecute', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
Set-Acl -LiteralPath $target -AclObject $acl -ErrorAction Stop

# This script stops the tray, so the tray cannot read its exit code. The result goes to a file the next tray start shows once.
function Write-ActionResult([bool]$Ok, [string]$Message) {
    try {
        $base = if ($env:ProgramData) { $env:ProgramData } else { 'C:\ProgramData' }
        $dir = Join-Path $base 'AiDevHelpers\tray'
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        [pscustomobject]@{ action = 'install'; ok = $Ok; message = $Message; at = (Get-Date).ToUniversalTime().ToString('o') } |
            ConvertTo-Json | Set-Content -LiteralPath (Join-Path $dir 'last-action.json') -Encoding utf8
    }
    catch { Write-Warning "could not write the result file: $_" }
}

# The service holds its files open while it runs. Stop it before an in-place update copies over them.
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
function Stop-AiDevService {
    param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$Reason, [int]$TimeoutSeconds = 60)
    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if (-not $service -or $service.Status -eq 'Stopped') { return }
    Write-StopLog -Action "stop service $Name" -Reason $Reason
    # A plain stop goes through the service control manager. Never forced.
    Stop-Service -Name $Name -ErrorAction SilentlyContinue
    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds($TimeoutSeconds))
}
if ($existing) {
    Stop-AiDevService -Name $serviceName -Reason 'reinstall replaces the service' -TimeoutSeconds 30
}

# A tray or MCP.Http left running from an earlier install holds its files open. Stop them before copying over them.
$stale = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($target, [StringComparison]::OrdinalIgnoreCase) })
if ($stale.Count -gt 0) { Stop-AiDevProcess -Process $stale -Reason 'files under the install folder must be free to copy' }

# The built-in plugins are replaced as a whole: a file left from an older version would fail its plugin's hash check.
$pluginTarget = Join-Path $target 'Plugins'
if (Test-Path -LiteralPath $pluginTarget) { Remove-Item -LiteralPath $pluginTarget -Recurse -Force -ErrorAction Stop }

Copy-Item -Path (Join-Path $SourceFolder '*') -Destination $target -Recurse -Force -ErrorAction Stop
# Keep a copy of the package under ProgramData, so the repair script can restore an altered file without the installer. Only
# Administrators and SYSTEM may write there, because repair runs elevated and copies from it.
$repairRoot = Join-Path $env:ProgramData 'AiDevHelpers\repair'
if (Test-Path -LiteralPath $repairRoot) { Remove-Item -LiteralPath $repairRoot -Recurse -Force }
New-Item -ItemType Directory -Path $repairRoot | Out-Null
$repairAcl = Get-Acl -LiteralPath $repairRoot
$repairAcl.SetAccessRuleProtection($true, $false)
foreach ($sid in @('S-1-5-32-544', 'S-1-5-18')) {
    $repairAcl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new((New-Object System.Security.Principal.SecurityIdentifier $sid), 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
}
$repairAcl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new((New-Object System.Security.Principal.SecurityIdentifier 'S-1-5-32-545'), 'ReadAndExecute', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
Set-Acl -LiteralPath $repairRoot -AclObject $repairAcl -ErrorAction Stop
Copy-Item -Path (Join-Path $SourceFolder '*') -Destination $repairRoot -Recurse -Force -ErrorAction Stop
$hostExe = Join-Path $target 'AiDevHelpers.Host.exe'

if (-not $existing) {
& sc.exe create $serviceName binPath= "`"$hostExe`"" start= auto obj= LocalSystem DisplayName= 'AiDevHelpers' | Out-Null
if ($LASTEXITCODE -ne 0) { Write-ActionResult $false "sc.exe create failed with $LASTEXITCODE."; Write-Error "sc.exe create failed with $LASTEXITCODE."; exit 5 }

# Restart on failure: after 5, 10 and 30 seconds; the failure count resets after a day.
& sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
# failureflag makes a non-zero exit run those actions. The in-place update exits with code 1 to restart on the new files.
& sc.exe failureflag $serviceName 1 | Out-Null
}

# Members of the AiDevTools group can start, stop, reconfigure and query the service without UAC (unit 8.3). The installing
# user joins the group, and the group's SID gets the ACE, so the grant is not tied to one account. Runs on fresh installs and
# in-place upgrades; the ACE is added only when it is missing. Uninstall removes the service and the grant with it.
if (-not (Get-LocalGroup -Name AiDevTools -ErrorAction SilentlyContinue)) { New-LocalGroup -Name AiDevTools | Out-Null }
$installer = [Security.Principal.WindowsIdentity]::GetCurrent().Name
if (-not (Get-LocalGroupMember -Group AiDevTools -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $installer })) { Add-LocalGroupMember -Group AiDevTools -Member $installer }
$groupSid = (New-Object System.Security.Principal.NTAccount 'AiDevTools').Translate([System.Security.Principal.SecurityIdentifier]).Value
$grant = "(A;;RPWPDCLCCCLORC;;;$groupSid)"
$sddl = (& sc.exe sdshow $serviceName | Where-Object { $_ -match '^D:' } | Select-Object -First 1)
if (-not $sddl) { Write-ActionResult $false 'sc.exe sdshow returned no security descriptor.'; Write-Error 'sc.exe sdshow returned no security descriptor.'; exit 5 }
$sddl = $sddl.Trim()
if (-not $sddl.Contains($grant)) {
    $sacl = $sddl.IndexOf('S:(')
    $newSddl = if ($sacl -ge 0) { $sddl.Substring(0, $sacl) + $grant + $sddl.Substring($sacl) } else { $sddl + $grant }
    & sc.exe sdset $serviceName $newSddl | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-ActionResult $false "sc.exe sdset failed with $LASTEXITCODE."; Write-Error "sc.exe sdset failed with $LASTEXITCODE."; exit 5 }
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
Set-MachinePath $target
& sc.exe start $serviceName | Out-Null
$verb = if ($existing) { 'updated' } else { 'installed' }
Write-ActionResult $true "$verb $serviceName at $target"
Write-Output "$verb $serviceName at $target"
exit 0
