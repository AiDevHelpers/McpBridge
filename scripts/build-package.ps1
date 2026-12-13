# Publishes the three tray-side programs (the service Host, the HTTP MCP, the tray) into artifacts/package for the installer.
# Usage: scripts/build-package.ps1 -Version 0.1.0-dev [-Configuration Debug]
# Debug packages are for local testing: the Debug Host also accepts packages signed with the dev key. Release (default) is what CI ships.
param(
    [string]$Version = '0.1.0-dev',
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$out = Join-Path $repo 'artifacts\package'
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
New-Item -ItemType Directory -Path $out | Out-Null

$projects = @(
    'src\Tray\Host\src\AiDevHelpers.Host.csproj',
    'src\Tray\MCP.Http\src\AiDevHelpers.MCP.Http.csproj',
    'src\Tray\Tray\src\AiDevHelpers.Tray.csproj',
    'src\ScriptHelper\client\AiDevHelpers.ScriptHelper.Client.csproj',
    'src\MCP\Shim\src\AiDevHelpers.MCP.Shim.csproj'
)
foreach ($p in $projects) {
    dotnet publish (Join-Path $repo $p) -c $Configuration -o $out "-p:Version=$Version"
    if ($LASTEXITCODE -ne 0) { throw "publish failed: $p" }
}

# The broker goes in its own folder: the setup script copies it to the admin-only ProgramData bin that scripthelper trusts.
$broker = Join-Path $out 'broker'
dotnet publish (Join-Path $repo 'src\ScriptHelper\broker\AiDevHelpers.ScriptHelper.Broker.csproj') -c $Configuration -o $broker "-p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw 'publish failed: broker' }
if (-not (Test-Path -LiteralPath (Join-Path $broker 'scripthelper-broker.exe'))) { throw 'missing scripthelper-broker.exe in the package' }

# The tray runs install-vs-extension.ps1 from the package root (its folder is the tray's package folder), as the signed-in user.
# The script finds its VSIX beside it, under extensions\.
$vsixOut = Join-Path $out 'extensions'
New-Item -ItemType Directory -Path $vsixOut -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'scripts\install-vs-extension.ps1') -Destination $out -Force
Copy-Item -LiteralPath (Join-Path $repo 'scripts\install-vscode-extension.ps1') -Destination $out -Force
$vsix = Join-Path $repo 'src\Installers\Vs2026\Installer\src\AiDevHelpers.Installers.Vs2026.Installer.vsix'
if (-not (Test-Path -LiteralPath $vsix)) { throw "missing VSIX: $vsix (run scripts/build-vs-extension-vsix.ps1 first)" }
Copy-Item -LiteralPath $vsix -Destination $vsixOut -Force
# The VS Code installer reads extensions\aidevhelpers-vscode.vsix beside it.
$codeVsix = Join-Path $repo 'src\Installers\VsCode\Installer\AiDevTools.VsCode\aidevhelpers-vscode.vsix'
if (-not (Test-Path -LiteralPath $codeVsix)) { throw "missing VS Code VSIX: $codeVsix" }
Copy-Item -LiteralPath $codeVsix -Destination $vsixOut -Force

Set-Content -LiteralPath (Join-Path $out 'version.txt') -Value $Version -Encoding ascii
foreach ($exe in 'AiDevHelpers.Host.exe', 'AiDevHelpers.MCP.Http.exe', 'AiDevHelpers.Tray.exe', 'AiDevHelpers.MCP.Shim.exe', 'scripthelper.exe') {
    if (-not (Test-Path -LiteralPath (Join-Path $out $exe))) { throw "missing $exe in the package" }
}
# The shim is framework-dependent: without its runtimeconfig.json and deps.json it fails at launch ("hostpolicy.dll not found").
foreach ($file in 'AiDevHelpers.MCP.Shim.runtimeconfig.json', 'AiDevHelpers.MCP.Shim.deps.json') {
    if (-not (Test-Path -LiteralPath (Join-Path $out $file))) { throw "missing $file in the package" }
}
Write-Output "package $Version in $out"
