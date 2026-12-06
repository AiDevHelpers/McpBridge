#Requires -Version 7
<#
Installs the prebuilt AiDevHelpers IDE Bridge VSIX into VS Code. This is the packaged counterpart of update-vscode-extension.ps1,
which builds from the repo. VS Code can stay open; reload its window afterwards. The tray runs it with pwsh -File as the signed-in user.
#>
[CmdletBinding()]
param(
    [string]$Vsix = (Join-Path $PSScriptRoot 'extensions\aidevhelpers-vscode.vsix')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Vsix)) { throw "VSIX not found at $Vsix." }
$code = Get-Command code -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $code) { throw "The VS Code command line ('code') is not on PATH. Install VS Code or add its bin folder to PATH." }

& $code.Source --install-extension $Vsix --force
if ($LASTEXITCODE -ne 0) { throw "code --install-extension failed with exit code $LASTEXITCODE." }
# VS Code Insiders has its own command line; install there too when it is present.
$codeInsiders = Get-Command code-insiders -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($codeInsiders) {
    & $codeInsiders.Source --install-extension $Vsix --force
    if ($LASTEXITCODE -ne 0) { throw "code-insiders --install-extension failed with exit code $LASTEXITCODE." }
    Write-Output 'Installed the AiDevHelpers IDE Bridge into VS Code Insiders.'
}
Write-Output 'Installed the AiDevHelpers IDE Bridge into VS Code. Reload the VS Code window to activate it.'

