#Requires -Version 7
<#
Installs the prebuilt AiDevHelpers IDE Bridge VSIX into the VS Code editions the user ticks: VS Code, and VS Code Insiders when it is
present. This is the packaged counterpart of update-vscode-extension.ps1, which builds from the repo. It shows an installer window like
the Visual Studio VSIX installer: first a list of editions with checkboxes and Install / Cancel, then a progress bar, the install log,
and Cancel while it runs, Close when it is done. The window stays open until you close it so the result can be read. VS Code can stay
open; reload its window afterwards. The tray runs it with pwsh -File as the signed-in user.
#>
[CmdletBinding()]
param(
    [string]$Vsix = (Join-Path $PSScriptRoot 'extensions\aidevhelpers-vscode.vsix'),
    # Comma-separated editions to install into ('code', 'code-insiders'). When given, no window is shown: the setup wizard has already
    # asked, and runs this hidden. Without it the script shows its own window with checkboxes (the tray uses that).
    [string]$Editions = '',
    # Install installs over the installed copy (--force). Reinstall uninstalls it first. Repair installs only when the extension is
    # missing or its version differs from the packaged one.
    [ValidateSet('Install', 'Reinstall', 'Repair')]
    [string]$Mode = 'Install'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

if (-not (Test-Path -LiteralPath $Vsix)) { throw "VSIX not found at $Vsix." }
$code = Get-Command code -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
$codeInsiders = Get-Command code-insiders -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $code -and -not $codeInsiders) { throw "Neither 'code' nor 'code-insiders' is on PATH. Install VS Code or add its bin folder to PATH." }

$targets = @()
if ($code) { $targets += [pscustomobject]@{ Id = 'code'; Label = 'Visual Studio Code'; Exe = $code.Source } }
if ($codeInsiders) { $targets += [pscustomobject]@{ Id = 'code-insiders'; Label = 'Visual Studio Code Insiders'; Exe = $codeInsiders.Source } }

# The packaged extension's id and version, read from the VSIX (a zip with extension/package.json).
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($Vsix)
try {
    $manifest = ([System.IO.StreamReader]::new($archive.GetEntry('extension/package.json').Open())).ReadToEnd() | ConvertFrom-Json
}
finally { $archive.Dispose() }
$extensionId = "$($manifest.publisher).$($manifest.name)".ToLowerInvariant()
$packagedVersion = [string]$manifest.version

# Applies the mode to one edition before the install. Returns $false when Repair finds the extension already at the packaged version.
function Initialize-Mode($target) {
    if ($Mode -eq 'Reinstall') {
        & $target.Exe --uninstall-extension $extensionId 2>&1 | Out-Null
    }
    elseif ($Mode -eq 'Repair') {
        $installed = @(& $target.Exe --list-extensions --show-versions 2>$null) | Where-Object { "$_".ToLowerInvariant().StartsWith("$extensionId@") }
        if ($installed -and ("$installed".Split('@')[1].Trim() -eq $packagedVersion)) { return $false }
    }
    return $true
}

# Headless: the setup wizard already asked which editions, so install into those with no window.
if ($Editions) {
    $wanted = @($Editions -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $failed = @()
    foreach ($target in $targets | Where-Object { $wanted -contains $_.Id }) {
        if (-not (Initialize-Mode $target)) { Write-Output "$($target.Label) is already up to date ($packagedVersion)."; continue }
        Write-Output "Installing into $($target.Label) ($($target.Exe))"
        $lines = & $target.Exe --install-extension $Vsix --force 2>&1
        $lines | Where-Object { $_ -and "$_" -notmatch 'DEP0169|trace-deprecation' } | ForEach-Object { Write-Output "  $_" }
        if ($LASTEXITCODE -ne 0) { $failed += "$($target.Label) (exit code $LASTEXITCODE)" }
    }
    if ($failed.Count -gt 0) { throw "VS Code install failed: $($failed -join '; ')" }
    exit 0
}

$script:phase = 'choose'
$script:cancelled = $false
$script:closed = $false
$font = New-Object System.Drawing.Font('Segoe UI', 10)

$form = New-Object System.Windows.Forms.Form
$form.Text = 'VSIX Installer'
$form.Font = $font
$form.ClientSize = New-Object System.Drawing.Size(720, 440)
$form.StartPosition = 'CenterScreen'
$form.FormBorderStyle = 'FixedDialog'
$form.MaximizeBox = $false
$form.MinimizeBox = $false
$form.ControlBox = $false

$title = New-Object System.Windows.Forms.Label
$title.Text = 'Install AiDevHelpers IDE Bridge into:'
$title.Font = New-Object System.Drawing.Font('Segoe UI', 13, [System.Drawing.FontStyle]::Bold)
$title.Location = New-Object System.Drawing.Point(20, 16)
$title.AutoSize = $true
$form.Controls.Add($title)

$bar = New-Object System.Windows.Forms.ProgressBar
$bar.Style = 'Marquee'
$bar.MarqueeAnimationSpeed = 30
$bar.Location = New-Object System.Drawing.Point(20, 56)
$bar.Size = New-Object System.Drawing.Size(680, 24)
$bar.Visible = $false
$form.Controls.Add($bar)

$status = New-Object System.Windows.Forms.Label
$status.Text = 'Tick the editions to install into, then click Install.'
$status.Location = New-Object System.Drawing.Point(20, 90)
$status.Size = New-Object System.Drawing.Size(680, 24)
$form.Controls.Add($status)

# Choose phase: one checkbox per edition. Running phase: the same list shows each edition's result.
$products = New-Object System.Windows.Forms.CheckedListBox
$products.Location = New-Object System.Drawing.Point(20, 122)
$products.Size = New-Object System.Drawing.Size(680, 70)
$products.CheckOnClick = $true
$products.IntegralHeight = $false
foreach ($target in $targets) { [void]$products.Items.Add($target.Label, $true) }
$form.Controls.Add($products)

$log = New-Object System.Windows.Forms.TextBox
$log.Multiline = $true
$log.ReadOnly = $true
$log.ScrollBars = 'Vertical'
$log.Font = New-Object System.Drawing.Font('Consolas', 9.5)
$log.Location = New-Object System.Drawing.Point(20, 204)
$log.Size = New-Object System.Drawing.Size(680, 176)
$log.Visible = $false
$form.Controls.Add($log)

$install = New-Object System.Windows.Forms.Button
$install.Text = 'Install'
$install.Location = New-Object System.Drawing.Point(440, 392)
$install.Size = New-Object System.Drawing.Size(120, 32)
$install.Add_Click({ $script:phase = 'run' })
$form.Controls.Add($install)

$button = New-Object System.Windows.Forms.Button
$button.Text = 'Cancel'
$button.Location = New-Object System.Drawing.Point(580, 392)
$button.Size = New-Object System.Drawing.Size(120, 32)
$button.Add_Click({
    if ($script:phase -eq 'run') { $script:cancelled = $true } else { $script:closed = $true }
})
$form.Controls.Add($button)

function Write-Log([string]$text) {
    $log.AppendText($text + [Environment]::NewLine)
    [System.Windows.Forms.Application]::DoEvents()
}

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
# Keeps the window responsive until the process exits. Returns the exit code, or throws on Cancel.
function Wait-Responsive($process) {
    while (-not $process.HasExited) {
        [System.Windows.Forms.Application]::DoEvents()
        if ($script:cancelled) {
            Stop-AiDevProcess -Process $process -Reason 'install cancelled by user' -GraceSeconds 3
            throw 'The install was cancelled.'
        }
        Start-Sleep -Milliseconds 100
    }
    return $process.ExitCode
}

$form.Show()

# Choose phase: wait for Install or Cancel.
while ($script:phase -eq 'choose' -and -not $script:closed) {
    [System.Windows.Forms.Application]::DoEvents()
    Start-Sleep -Milliseconds 100
}
if ($script:closed) {
    $form.Close()
    $form.Dispose()
    Write-Output 'No VS Code edition was installed into.'
    exit 0
}

$selected = @()
for ($i = 0; $i -lt $targets.Count; $i++) {
    if ($products.GetItemChecked($i)) { $selected += $targets[$i] }
}
if ($selected.Count -eq 0) {
    $form.Close()
    $form.Dispose()
    Write-Output 'No VS Code edition was ticked; nothing was installed.'
    exit 0
}

$products.Enabled = $false
$install.Visible = $false
$bar.Visible = $true
$log.Visible = $true
$title.Text = 'Installing AiDevHelpers IDE Bridge...'
$failures = @()
try {
    Write-Log "Package: $Vsix"
    for ($i = 0; $i -lt $targets.Count; $i++) {
        $target = $targets[$i]
        if ($selected -notcontains $target) {
            $products.Items[$i] = "$($target.Label): not selected"
            continue
        }
        if (-not (Initialize-Mode $target)) {
            $products.Items[$i] = "$($target.Label): already up to date ($packagedVersion)"
            Write-Log "$($target.Label) is already up to date ($packagedVersion)."
            continue
        }
        $status.Text = "Updating configuration for $($target.Label)"
        $products.Items[$i] = "$($target.Label): installing..."
        Write-Log "Installing into $($target.Label) ($($target.Exe))"

        $out = [IO.Path]::GetTempFileName()
        $err = [IO.Path]::GetTempFileName()
        try {
            $process = Start-Process -FilePath $target.Exe -ArgumentList @('--install-extension', "`"$Vsix`"", '--force') -PassThru -WindowStyle Hidden -RedirectStandardOutput $out -RedirectStandardError $err
            $exit = Wait-Responsive $process
            foreach ($line in (Get-Content -LiteralPath $out, $err -ErrorAction SilentlyContinue)) {
                if ($line -and $line -notmatch 'DEP0169|trace-deprecation') { Write-Log "  $line" }
            }
        }
        finally {
            Remove-Item -LiteralPath $out, $err -Force -ErrorAction SilentlyContinue
        }

        if ($exit -eq 0) {
            $products.Items[$i] = "$($target.Label): installed"
        }
        else {
            $products.Items[$i] = "$($target.Label): failed (exit code $exit)"
            $failures += $target.Label
        }
    }
}
catch {
    $failures += $_.Exception.Message
    Write-Log "Error: $($_.Exception.Message)"
}

$bar.Style = 'Continuous'
$bar.Value = 100
if ($failures.Count -eq 0) {
    $title.Text = 'Install complete'
    $status.Text = 'Reload the VS Code window to activate the extension.'
}
else {
    $title.Text = 'Install failed'
    $status.Text = 'See the log below.'
}
$script:phase = 'done'
$button.Text = 'Close'
while (-not $script:closed) {
    [System.Windows.Forms.Application]::DoEvents()
    Start-Sleep -Milliseconds 100
}
$form.Close()
$form.Dispose()

if ($failures.Count -gt 0) { throw "VS Code install failed: $($failures -join '; ')" }
Write-Output 'Installed the AiDevHelpers IDE Bridge into the ticked VS Code editions. Reload the VS Code window to activate it.'
