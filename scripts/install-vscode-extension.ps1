#Requires -Version 7
<#
Installs the prebuilt AiDevHelpers IDE Bridge VSIX into VS Code. This is the packaged counterpart of update-vscode-extension.ps1,
which builds from the repo. Shows a small progress window like the Visual Studio VSIX installer; Cancel stops the install.
VS Code can stay open; reload its window afterwards. The tray runs it with pwsh -File as the signed-in user.
#>
[CmdletBinding()]
param(
    [string]$Vsix = (Join-Path $PSScriptRoot 'extensions\aidevhelpers-vscode.vsix')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

if (-not (Test-Path -LiteralPath $Vsix)) { throw "VSIX not found at $Vsix." }
$code = Get-Command code -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $code) { throw "The VS Code command line ('code') is not on PATH. Install VS Code or add its bin folder to PATH." }
# VS Code Insiders has its own command line; install there too when it is present.
$codeInsiders = Get-Command code-insiders -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1

$script:cancelled = $false
$form = New-Object System.Windows.Forms.Form
$form.Text = 'VSIX Installer'
$form.Size = New-Object System.Drawing.Size(480, 190)
$form.StartPosition = 'CenterScreen'
$form.FormBorderStyle = 'FixedDialog'
$form.MaximizeBox = $false
$form.MinimizeBox = $false
$form.ControlBox = $false

$title = New-Object System.Windows.Forms.Label
$title.Text = 'Installing AiDevHelpers IDE Bridge...'
$title.Font = New-Object System.Drawing.Font($form.Font, [System.Drawing.FontStyle]::Bold)
$title.Location = New-Object System.Drawing.Point(16, 14)
$title.AutoSize = $true
$form.Controls.Add($title)

$bar = New-Object System.Windows.Forms.ProgressBar
$bar.Style = 'Marquee'
$bar.MarqueeAnimationSpeed = 30
$bar.Location = New-Object System.Drawing.Point(16, 44)
$bar.Size = New-Object System.Drawing.Size(440, 22)
$form.Controls.Add($bar)

$status = New-Object System.Windows.Forms.Label
$status.Location = New-Object System.Drawing.Point(16, 76)
$status.Size = New-Object System.Drawing.Size(440, 20)
$form.Controls.Add($status)

$cancel = New-Object System.Windows.Forms.Button
$cancel.Text = 'Cancel'
$cancel.Location = New-Object System.Drawing.Point(356, 112)
$cancel.Size = New-Object System.Drawing.Size(100, 28)
$cancel.Add_Click({ $script:cancelled = $true })
$form.Controls.Add($cancel)

# Runs one code command line install and keeps the window responsive until it exits. Throws on failure or Cancel.
function Install-Into([string]$exe, [string]$label) {
    $status.Text = "Updating configuration for $label"
    $process = Start-Process -FilePath $exe -ArgumentList @('--install-extension', $Vsix, '--force') -PassThru -WindowStyle Hidden
    while (-not $process.HasExited) {
        [System.Windows.Forms.Application]::DoEvents()
        if ($script:cancelled) {
            $process.Kill()
            throw 'The install was cancelled.'
        }
        Start-Sleep -Milliseconds 100
    }
    if ($process.ExitCode -ne 0) { throw "$label install failed with exit code $($process.ExitCode)." }
}

$form.Show()
try {
    Install-Into $code.Source 'VS Code'
    if ($codeInsiders) { Install-Into $codeInsiders.Source 'VS Code Insiders' }
}
finally {
    $form.Close()
    $form.Dispose()
}
Write-Output 'Installed the AiDevHelpers IDE Bridge into VS Code. Reload the VS Code window to activate it.'
