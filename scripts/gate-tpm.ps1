# Runs the Category=Tpm tests elevated. They need administrator rights and a TPM, so the other test steps exclude them.
# Run after gate-build.ps1: it reuses the Release build. Asks for UAC when this shell is not elevated; through Script Helper
# (.elevated.json) it runs in the broker with no prompt and takes the repo folder as -Root.
param([string]$Configuration = 'Release', [string]$Root, [switch]$WritePin)

# The result of a run: a failing exit code is kept; a missing exit code (the UAC prompt was cancelled) or a run that shows no test
# summary with at least one test is a failure, so a run that did not happen can never pass the gate.
function Resolve-GateExit {
    param($ExitCode, [string[]]$Output)
    if ($null -eq $ExitCode) { return 1 }
    if ($ExitCode -ne 0) { return [int]$ExitCode }
    $summary = $Output | Select-String -Pattern '(?:Passed|Failed)!.*Total:\s+(\d+)' | Select-Object -Last 1
    if (-not $summary -or [int]$summary.Matches[0].Groups[1].Value -lt 1) { return 1 }
    return 0
}

# A dot-source (the tests do this) only defines the function above.
if ($MyInvocation.InvocationName -eq '.') { return }

try {
    $ErrorActionPreference = 'Stop'

    # The script runs with administrator rights, so it refuses to run unless its hash matches the pin committed in scripts/gate-tpm.sha256.
    # A changed script shows up as a pin change in git. To accept a reviewed change, run this script once with -WritePin and commit the pin.
    $self = Join-Path $PSScriptRoot 'gate-tpm.ps1'
    $pinFile = Join-Path $PSScriptRoot 'gate-tpm.sha256'
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
    if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
    if (-not (Test-Path -LiteralPath $pinFile)) { throw 'No pin file. Run with -WritePin after review.' }
    $pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
    if ($pinned -ne $actual) { throw "gate-tpm.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin." }

    # The broker runs a staged copy of this script, so the repo folder cannot come from $PSScriptRoot there: it is passed as -Root.
    if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
    $project = Join-Path $Root 'src\ScriptHelper\tests\AiDevHelpers.ScriptHelper.Core.Tests.csproj'
    # .runsettings excludes Category=Tpm and a command-line filter is combined with it, so clear the settings file here.
    $testArgs = @('test', $project, '-c', $Configuration, '--no-build', '--filter', 'Category=Tpm', '-p:RunSettingsFilePath=')

    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $elevated = ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if ($elevated) {
        $lines = & dotnet @testArgs 2>&1 | ForEach-Object { "$_" }
        $lines
        exit (Resolve-GateExit -ExitCode $LASTEXITCODE -Output $lines)
    }

    # An elevated process cannot write to this console, so it logs to a file and reports its exit code.
    $log = Join-Path ([IO.Path]::GetTempPath()) "gate-tpm-$PID.log"
    $quoted = ($testArgs | ForEach-Object { "'$_'" }) -join ','
    $command = "& dotnet @($quoted) *> '$log'; exit `$LASTEXITCODE"
    $process = Start-Process pwsh -Verb RunAs -Wait -PassThru -ArgumentList '-NoProfile', '-Command', $command
    $lines = if (Test-Path $log) { Get-Content $log; Remove-Item $log }
    $lines
    exit (Resolve-GateExit -ExitCode $process.ExitCode -Output $lines)
}
catch {
    Write-Host "gate-tpm failed: $($_.Exception.Message)"
    exit 1
}
