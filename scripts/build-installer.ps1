# Builds the package, adds the pinned service scripts to it, and compiles the Inno Setup installer into artifacts/installer.
# Usage: scripts/build-installer.ps1 -Version 0.1.0-dev [-Configuration Debug]
param(
    [string]$Version = '0.1.0-dev',
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'build-package.ps1') -Version $Version -Configuration $Configuration
if ($LASTEXITCODE -ne 0) { throw 'package build failed' }

# The service scripts travel with the package. Each keeps its own committed pin, so the copies must match the pinned files.
$pkg = Join-Path $repo 'artifacts\package'
foreach ($name in 'service-install.ps1', 'service-install.sha256', 'service-uninstall.ps1', 'service-uninstall.sha256', 'service-repair.ps1', 'service-repair.sha256', 'script-helper-install.ps1', 'script-helper-install.sha256', 'stop-broker.ps1', 'stop-broker.sha256') {
    Copy-Item -LiteralPath (Join-Path $repo "scripts\$name") -Destination $pkg -Force
}

# The broker setup checks OpenSolution.exe against this pin. The exe differs with every commit, so the pin is of the exe packaged here.
$openSolution = Join-Path $pkg 'broker\AiDevHelpers.OpenSolution.exe'
Set-Content -LiteralPath (Join-Path $pkg 'open-solution.sha256') -Value (Get-FileHash -Algorithm SHA256 -LiteralPath $openSolution).Hash -Encoding ascii

# The extension install scripts run as the signed-in user from the tray's Services page, with prebuilt VSIX files beside them. They are not
# elevated, so they have no pin. The VS Code package step builds, lints and tests the extension; -NoPackageInstall stops before installing it.
foreach ($name in 'install-vs-extension.ps1', 'install-vscode-extension.ps1') {
    Copy-Item -LiteralPath (Join-Path $repo "scripts\$name") -Destination $pkg -Force
}
& (Join-Path $PSScriptRoot 'build-vs-extension-vsix.ps1')
& (Join-Path $PSScriptRoot 'update-vscode-extension.ps1') -NoPackageInstall
$extensions = Join-Path $pkg 'extensions'
New-Item -ItemType Directory -Path $extensions -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'src\Installers\Vs2026\Installer\src\AiDevHelpers.Installers.Vs2026.Installer.vsix') -Destination $extensions -Force
Copy-Item -LiteralPath (Join-Path $repo 'src\Installers\VsCode\Installer\AiDevTools.VsCode\aidevhelpers-vscode.vsix') -Destination $extensions -Force

# scripthelper reads the package's own manifest: its script paths are relative to the package folder, which is where the installer puts them.
New-Item -ItemType Directory -Path (Join-Path $pkg '.aidevhelpers') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'installer\package.elevated.json') -Destination (Join-Path $pkg '.aidevhelpers\elevated.json') -Force

$iscc = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
if (-not (Test-Path -LiteralPath $iscc)) { throw "Inno Setup not found at $iscc" }
# The installer downloads the latest SimpleModelServer GitHub release at setup time and checks its SHA-256 before it runs it.
$null = & (Join-Path $PSScriptRoot 'fetch-simple-model-server.ps1')
if ($LASTEXITCODE -ne 0) { throw 'fetching the SimpleModelServer release failed' }
$sms = Get-Content -LiteralPath (Join-Path $repo 'artifacts\sms\latest.json') -Raw | ConvertFrom-Json
& $iscc "/DAppVersion=$Version" "/DSmsUrl=$($sms.url)" "/DSmsFile=$($sms.file)" "/DSmsSha256=$($sms.sha256)" (Join-Path $repo 'installer\AiDevHelpers.iss')
if ($LASTEXITCODE -ne 0) { throw 'installer build failed' }
Write-Output (Join-Path $repo "artifacts\installer\AiDevHelpers-Setup-$Version.exe")
