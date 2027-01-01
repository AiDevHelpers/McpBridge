# Publishes the three tray-side programs (the service Host, the HTTP MCP, the tray) into artifacts/package for the installer.
# Usage: scripts/build-package.ps1 [-Version <x>] [-Configuration Debug]
# Without -Version the package uses version.txt at the repo root, the same version every project builds with.
# Debug packages are for local testing: the Debug Host also accepts packages signed with the dev key. Release (default) is what CI ships.
param(
    [string]$Version,
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release',
    # Writes scripts/open-solution.sha256 from the built AiDevHelpers.OpenSolution.exe. Review the exe first; the installer checks it.
    [switch]$WriteOpenSolutionPin
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $Version) {
    # version.txt with its patch number replaced by the commit count: 0.1.0-dev builds as 0.1.<commits>-dev.
    $template = (Get-Content -LiteralPath (Join-Path $repo 'version.txt') -Raw).Trim()
    $commits = (& git -C $repo rev-list --count HEAD).Trim()
    $Version = [regex]::Replace($template, '^(\d+\.\d+)\.\d+', "`${1}.$commits")
}
$out = Join-Path $repo 'artifacts\package'
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
New-Item -ItemType Directory -Path $out | Out-Null

$projects = @(
    'src\Tray\Host\src\AiDevHelpers.Host.csproj',
    'src\Tray\MCP.Http\src\AiDevHelpers.MCP.Http.csproj',
    'src\Tray\Tray\src\AiDevHelpers.Tray.csproj',
    'src\ScriptHelper\client\AiDevHelpers.ScriptHelper.Client.csproj',
    'src\MCP\Shim\src\AiDevHelpers.MCP.Shim.csproj',
    'src\Helpers\Data\Database.Sqlite\tool\AiDevHelpers.Data.Database.Tool.csproj'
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

# The broker's open kind runs AiDevHelpers.OpenSolution.exe from the same folder, so it is published beside the broker.
dotnet publish (Join-Path $repo 'src\OpenSolution\src\AiDevHelpers.OpenSolution.csproj') -c $Configuration -o $broker "-p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw 'publish failed: OpenSolution' }
$openSolutionExe = Join-Path $broker 'AiDevHelpers.OpenSolution.exe'
if (-not (Test-Path -LiteralPath $openSolutionExe)) { throw 'missing AiDevHelpers.OpenSolution.exe in the broker folder' }
if ($WriteOpenSolutionPin) {
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $openSolutionExe).Hash
    Set-Content -LiteralPath (Join-Path $repo 'scripts\open-solution.sha256') -Value $hash -Encoding ascii
    Write-Output "pinned AiDevHelpers.OpenSolution.exe $hash"
}

# The tray runs install-vs-extension.ps1 from the package root (its folder is the tray's package folder), as the signed-in user.
# The script finds its VSIX beside it, under extensions\.
$vsixOut = Join-Path $out 'extensions'
New-Item -ItemType Directory -Path $vsixOut -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'scripts\install-vs-extension.ps1') -Destination $out -Force
Copy-Item -LiteralPath (Join-Path $repo 'scripts\install-vscode-extension.ps1') -Destination $out -Force

# The Services page runs the service scripts from the package root, elevated through scripthelper. Each one checks its own pin in
# the same folder, and .aidevhelpers\elevated.json is the manifest scripthelper reads for this folder.
$elevated = 'service-install.ps1', 'service-uninstall.ps1', 'sms-uninstall.ps1', 'service-reinstall.ps1', 'stop-broker.ps1', 'set-broker-at-logon.ps1'
foreach ($name in $elevated) {
    $pin = [IO.Path]::ChangeExtension($name, '.sha256')
    foreach ($file in $name, $pin) {
        $source = Join-Path $repo "scripts\$file"
        if (-not (Test-Path -LiteralPath $source)) { throw "missing $file in scripts/" }
        Copy-Item -LiteralPath $source -Destination $out -Force
    }
}
$manifest = [ordered]@{
    scripts = @(
        [ordered]@{ path = 'service-install.ps1'; args = @('-SourceFolder', '%ProgramData%\AiDevHelpersStaging'); pins = @('service-install.sha256') },
        [ordered]@{ path = 'service-uninstall.ps1'; pins = @('service-uninstall.sha256') },
        [ordered]@{ path = 'sms-uninstall.ps1'; pins = @('sms-uninstall.sha256') },
        [ordered]@{ path = 'stop-broker.ps1'; pins = @('stop-broker.sha256') },
        [ordered]@{ path = 'set-broker-at-logon.ps1'; pins = @('set-broker-at-logon.sha256') }
    )
}
New-Item -ItemType Directory -Path (Join-Path $out '.aidevhelpers') -Force | Out-Null
Set-Content -LiteralPath (Join-Path $out '.aidevhelpers\elevated.json') -Value ($manifest | ConvertTo-Json -Depth 5) -Encoding ascii
$vsix = Join-Path $repo 'src\Installers\Vs2026\Installer\src\AiDevHelpers.Installers.Vs2026.Installer.vsix'
if (-not (Test-Path -LiteralPath $vsix)) { throw "missing VSIX: $vsix (run scripts/build-vs-extension-vsix.ps1 first)" }
Copy-Item -LiteralPath $vsix -Destination $vsixOut -Force
# The VS Code installer reads extensions\aidevhelpers-vscode.vsix beside it.
$codeVsix = Join-Path $repo 'src\Installers\VsCode\Installer\AiDevTools.VsCode\aidevhelpers-vscode.vsix'
if (-not (Test-Path -LiteralPath $codeVsix)) { throw "missing VS Code VSIX: $codeVsix" }
Copy-Item -LiteralPath $codeVsix -Destination $vsixOut -Force

# The sample plugins ship beside the program as Plugins\<Name>\, where the host loads built-in plugins from. Each is packed to a
# <Name>-<version>.zip, then extracted here; a missing one fails the build.
$pluginZips = Join-Path $repo 'artifacts\plugin-zips'
if (Test-Path -LiteralPath $pluginZips) { Remove-Item -LiteralPath $pluginZips -Recurse -Force }
& (Join-Path $PSScriptRoot 'pack-sample-plugins.ps1') -Configuration $Configuration -OutputDir $pluginZips -NoPause
if ($LASTEXITCODE -ne 0) { throw 'sample plugin pack failed' }
foreach ($name in 'Notes', 'NotesReport', 'Cookbook') {
    $zip = @(Get-ChildItem -LiteralPath $pluginZips -Filter "$name-*.zip")
    if ($zip.Count -ne 1) { throw "expected one $name zip in $pluginZips, found $($zip.Count)" }
    Expand-Archive -LiteralPath $zip[0].FullName -DestinationPath (Join-Path $out "Plugins\$name") -Force
}

Set-Content -LiteralPath (Join-Path $out 'version.txt') -Value $Version -Encoding ascii
foreach ($exe in 'AiDevHelpers.Host.exe', 'AiDevHelpers.MCP.Http.exe', 'AiDevHelpers.Tray.exe', 'AiDevHelpers.MCP.Shim.exe', 'scripthelper.exe') {
    if (-not (Test-Path -LiteralPath (Join-Path $out $exe))) { throw "missing $exe in the package" }
}
# The shim is framework-dependent: without its runtimeconfig.json and deps.json it fails at launch ("hostpolicy.dll not found").
foreach ($file in 'AiDevHelpers.MCP.Shim.runtimeconfig.json', 'AiDevHelpers.MCP.Shim.deps.json') {
    if (-not (Test-Path -LiteralPath (Join-Path $out $file))) { throw "missing $file in the package" }
}
Write-Output "package $Version in $out"
