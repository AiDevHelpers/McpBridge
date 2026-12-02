# Tests the installed service's repair: reinstalls from the built installer, alters an installed file, runs the installed repair script,
# and checks that the file is restored and the service answers. Changes the installed service, so it runs elevated.
# It checks its own SHA-256 against scripts/test-service-repair.sha256 before it does anything. Pass -WritePin to pin a reviewed change.
param([switch]$WritePin)

try {
    $ErrorActionPreference = 'Stop'

    $self = Join-Path $PSScriptRoot 'test-service-repair.ps1'
    $pinFile = Join-Path $PSScriptRoot 'test-service-repair.sha256'
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
    if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
    if (-not (Test-Path -LiteralPath $pinFile)) { throw 'No pin file. Review the script, then run it with -WritePin.' }
    $pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
    if ($pinned -ne $actual) { throw "test-service-repair.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin." }

    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'refused: the test changes the installed service and needs an elevated shell.'
    }

    $repo = Split-Path -Parent $PSScriptRoot
    $setup = Join-Path $repo 'artifacts\installer\AiDevHelpers-Setup-0.1.0-dev.exe'
    $target = Join-Path $env:ProgramFiles 'AiDevHelpers'
    $repairRoot = Join-Path $env:ProgramData 'AiDevHelpers\repair'
    $victim = Join-Path $target 'service-uninstall.ps1'

    # Reinstall from the built installer, as a user would over an existing install.
    $install = Start-Process $setup -Wait -PassThru -ArgumentList '/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART'
    if ($install.ExitCode -ne 0) { throw "installer exit $($install.ExitCode)" }
    if (-not (Test-Path -LiteralPath (Join-Path $repairRoot 'service-install.ps1'))) { throw 'the installer did not keep the repair copy' }
    if (-not (Test-Path -LiteralPath (Join-Path $target 'service-repair.ps1'))) { throw 'the installer did not copy service-repair.ps1 into the install folder' }

    # Alter an installed file, then run the installed repair script.
    Add-Content -LiteralPath $victim -Value '# altered by test-service-repair'
    if ((Get-FileHash -LiteralPath $victim).Hash -eq (Get-FileHash -LiteralPath (Join-Path $repairRoot 'service-uninstall.ps1')).Hash) { throw 'the alteration did not change the file' }

    & (Join-Path $target 'service-repair.ps1')
    if ($LASTEXITCODE -ne 0) { throw "repair exit $LASTEXITCODE" }

    if ((Get-FileHash -LiteralPath $victim).Hash -ne (Get-FileHash -LiteralPath (Join-Path $repairRoot 'service-uninstall.ps1')).Hash) { throw 'repair did not restore the altered file' }
    if ((Get-Service -Name AiDevHelpers).Status -ne 'Running') { throw 'the service is not running after repair' }
    $health = (Invoke-WebRequest -Uri 'http://127.0.0.1:5058/healthz' -UseBasicParsing -TimeoutSec 10).StatusCode
    if ($health -ne 200) { throw "healthz answered $health" }

    Write-Output 'PASSED: altered file restored by repair; service running; healthz 200'
}
catch {
    Write-Host "FAILED: $($_.Exception.Message)" -ForegroundColor Red
    Read-Host 'Press Enter to close'
    exit 1
}

