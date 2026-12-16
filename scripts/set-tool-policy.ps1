# Sets the MCP server's per-category tool policy. Runs elevated, so it checks its own SHA-256 against scripts/set-tool-policy.sha256
# before it does anything. A changed script refuses until a reviewed change is pinned with -WritePin.
#   -Changes "git=deny;ide-read=request;files=allow"   category=mode pairs; allow removes the category's entry (allow is the default).
#   -Validate                                          checks the arguments and prints the result; writes nothing, needs no elevation.
# Exit codes: 0 done, 1 not elevated, 3 failed, 4 pin missing or wrong, 5 bad arguments.
param(
    [string]$Changes = '',
    [switch]$Validate,
    [switch]$WritePin
)

$ErrorActionPreference = 'Stop'
function Stop-With([int]$Code, [string]$Message) { [Console]::Error.WriteLine($Message); exit $Code }
$self = Join-Path $PSScriptRoot 'set-tool-policy.ps1'
$pinFile = Join-Path $PSScriptRoot 'set-tool-policy.sha256'
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $self).Hash
if ($WritePin) { Set-Content -LiteralPath $pinFile -Value $actual -Encoding ascii; Write-Output "pinned $actual"; exit 0 }
if (-not (Test-Path -LiteralPath $pinFile)) { Stop-With 4 'No pin file. Review the script, then run it with -WritePin.' }
$pinned = (Get-Content -LiteralPath $pinFile -Raw).Trim()
if ($pinned -ne $actual) { Stop-With 4 "set-tool-policy.ps1 hash $actual does not match the pin $pinned. Review the change, then run with -WritePin." }

# Must match ToolCatalog.Categories in AiDevHelpers.MCP.Core (a test compares them). server-control is left out: it can not be changed.
$categories = @('ide-read', 'ide-edit', 'ide-debug', 'code-index', 'semantic-index', 'planning', 'token-economy', 'code-work', 'files', 'git', 'build-test', 'process-exec',
    'containers-wsl', 'install-setup', 'config', 'models', 'diagnostics', 'localization-lint', 'timers', 'other')
$modes = @('allow', 'request', 'deny')

# Every pair is checked before anything is written; one bad pair refuses the whole change.
$wanted = [ordered]@{}
foreach ($pair in ($Changes -split ';' | Where-Object { $_ -ne '' })) {
    if ($pair -cnotmatch '^(?<category>[a-z-]+)=(?<mode>[a-z]+)$') { Stop-With 5 "refused: '$pair' is not category=mode." }
    if ($categories -cnotcontains $Matches['category']) { Stop-With 5 "refused: unknown category '$($Matches['category'])'." }
    if ($modes -cnotcontains $Matches['mode']) { Stop-With 5 "refused: unknown mode '$($Matches['mode'])'." }
    $wanted[$Matches['category']] = $Matches['mode']
}
if ($wanted.Count -eq 0) { Stop-With 5 'refused: no changes given.' }
if ($Validate) { Write-Output "valid: $($wanted.Count) change(s)"; exit 0 }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Stop-With 1 'refused: setting the tool policy needs an elevated shell.'
}

try {
    # Administrators and SYSTEM: full control. Users: read and execute. Nothing inherited. Same rules as AdminOnlyDirectory.BuildSecurity.
    $folder = Join-Path $env:ProgramData 'AiDevHelpers\mcp-http\policy'
    $sddl = 'O:BAG:SYD:PAI(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;OICI;0x1200a9;;;BU)'
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    $acl = New-Object System.Security.AccessControl.DirectorySecurity
    $acl.SetSecurityDescriptorSddlForm($sddl)
    Set-Acl -LiteralPath $folder -AclObject $acl

    # Start from the current file (now in an admin-only folder), apply the changes, and write atomically.
    $path = Join-Path $folder 'policy.json'
    $current = [ordered]@{}
    if (Test-Path -LiteralPath $path) {
        $existing = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
        if ($existing.categories) { foreach ($p in $existing.categories.PSObject.Properties) { $current[$p.Name] = [string]$p.Value } }
    }
    foreach ($name in $wanted.Keys) {
        if ($wanted[$name] -eq 'allow') { $current.Remove($name) } else { $current[$name] = $wanted[$name] }
    }
    $json = [ordered]@{ categories = $current } | ConvertTo-Json -Depth 3
    $temp = Join-Path $folder ('policy.' + [guid]::NewGuid().ToString('N') + '.tmp')
    Set-Content -LiteralPath $temp -Value $json -Encoding utf8
    Move-Item -LiteralPath $temp -Destination $path -Force
    Write-Output "policy set: $($wanted.Count) change(s)"
    exit 0
}
catch {
    Stop-With 3 "failed: $($_.Exception.Message)"
}
