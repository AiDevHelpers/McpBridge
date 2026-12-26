# Elevated steps for checking the sample plugins on the installed server (plan 2026-12-26-plugin-contracts, unit 6).
# Runs through the Script Helper broker. It checks its own SHA-256 against scripts/verify-plugins.sha256 before it does anything.
# Exit codes: 0 done, 1 not elevated, 2 step failed, 4 pin missing or wrong.
param(
    [ValidateSet('DenyProvider', 'AllowProvider', 'Restart', 'TamperContract', 'UntamperContract', 'Restore')]
    [string]$Step,
    [switch]$WritePin
)

try {
    $ErrorActionPreference = 'Stop'
    $self = Join-Path $PSScriptRoot 'verify-plugins.ps1'
    $pinFile = Join-Path $PSScriptRoot 'verify-plugins.sha256'
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
    if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
    if (-not (Test-Path -LiteralPath $pinFile) -or (Get-Content -LiteralPath $pinFile -Raw).Trim() -ne $actual) {
        [Console]::Error.WriteLine("verify-plugins.ps1 hash $actual does not match the pin.")
        exit 4
    }
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        [Console]::Error.WriteLine('refused: needs an elevated shell.')
        exit 1
    }
    if (-not $Step) { throw '-Step is required.' }

    $exe = Join-Path $env:ProgramFiles 'AiDevHelpers\AiDevHelpers.Host.exe'
    $user = Join-Path $env:ProgramData 'AiDevHelpers\plugins\user'
    $contract = Join-Path $user 'Notes\Notes.Contracts.dll'

    function Invoke-Plugins([string[]]$Arguments) {
        & $exe plugins @Arguments 2>&1 | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "plugins $($Arguments -join ' ') failed." }
    }

    switch ($Step) {
        'DenyProvider' { Invoke-Plugins disable, aidevhelpers.notes }
        'AllowProvider' { Invoke-Plugins enable, aidevhelpers.notes }
        'Restart' { Restart-Service AiDevHelpers }
        'TamperContract' {
            Stop-Service AiDevHelpers
            $stream = [IO.File]::Open($contract, [IO.FileMode]::Append)
            try { $stream.WriteByte(0) } finally { $stream.Dispose() }
            Start-Service AiDevHelpers
        }
        'UntamperContract' {
            Stop-Service AiDevHelpers
            $stream = [IO.File]::Open($contract, [IO.FileMode]::Open)
            try { $stream.SetLength($stream.Length - 1) } finally { $stream.Dispose() }
            Start-Service AiDevHelpers
        }
        'Restore' {
            Invoke-Plugins remove, aidevhelpers.notesreport
            Invoke-Plugins remove, aidevhelpers.notes
            Invoke-Plugins disable, aidevhelpers.notes
            Stop-Service AiDevHelpers
            foreach ($name in 'Notes', 'NotesReport') {
                $path = Join-Path $user $name
                if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
            }
            Start-Service AiDevHelpers
        }
    }
    Write-Output "done: $Step"
    exit 0
}
catch {
    [Console]::Error.WriteLine("verify-plugins $Step failed: $($_.Exception.Message)")
    exit 2
}
