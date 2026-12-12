# Repairs an installed AiDevHelpers: checks that the install folder and the service registration are present, then restarts the service.
# Runs elevated, so it checks its own SHA-256 against scripts/service-repair.sha256 before it does anything. A changed script
# refuses until a reviewed change is pinned with -WritePin. Reinstall for anything it cannot repair.
param([switch]$WritePin)

$self = Join-Path $PSScriptRoot 'service-repair.ps1'
$pinFile = Join-Path $PSScriptRoot 'service-repair.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Write-Error 'No pin file. Review the script, then run it with -WritePin.'; exit 4 }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Write-Error "service-repair.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin."; exit 4 }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error 'refused: repair needs an elevated shell.'
    exit 1
}

$target = Join-Path $env:ProgramFiles 'AiDevHelpers'
$source = Join-Path $env:ProgramData 'AiDevHelpers\repair'
if (-not (Test-Path -LiteralPath $source)) {
    Write-Error "refused: no repair copy at $source. Reinstall instead."
    exit 2
}

$service = Get-Service -Name AiDevHelpers -ErrorAction SilentlyContinue
if (-not $service) {
    Write-Error 'refused: the AiDevHelpers service is not registered. Reinstall instead.'
    exit 2
}

# Every file in the repair copy should match the installed file with the same name. Copy back any that are missing or differ.
$altered = @(Get-ChildItem -LiteralPath $source -Recurse -File | Where-Object {
    $installed = Join-Path $target $_.FullName.Substring($source.Length).TrimStart('\')
    -not (Test-Path -LiteralPath $installed) -or
        (Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
})

if ($altered.Count -gt 0) {
    # The service holds its files open while it runs, so stop it before copying over them.
    Stop-Service -Name AiDevHelpers -Force -ErrorAction SilentlyContinue
    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
    foreach ($file in $altered) {
        $relative = $file.FullName.Substring($source.Length).TrimStart('\')
        $destination = Join-Path $target $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination -Force -ErrorAction Stop
        Write-Output "restored: $relative"
    }
}

Start-Service -Name AiDevHelpers
(Get-Service -Name AiDevHelpers).WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
Write-Output "repaired: $($altered.Count) file(s) restored; service $((Get-Service -Name AiDevHelpers).Status)"
exit 0
