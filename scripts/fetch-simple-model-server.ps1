# Fetches the latest SimpleModelServer GitHub release for a build. The installer's SHA-256 is checked against the release's
# SHA256SUMS.txt. It writes artifacts/sms/latest.json (version, file, url, sha256) and returns the installer path.
# The installer is not kept in git. A missing release or a mismatched installer fails the build.
[CmdletBinding()]
param([string]$Destination = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts\sms'))

$ErrorActionPreference = 'Stop'
$headers = @{ 'User-Agent' = 'McpBridge-build'; 'Accept' = 'application/vnd.github+json' }
$release = Invoke-RestMethod -Uri 'https://api.github.com/repos/AiDevHelpers/SimpleModelServer/releases/latest' -Headers $headers
if ($release.draft -or $release.prerelease -or $release.tag_name -notmatch '^v(\d+\.\d+\.\d+)$') { throw "latest SimpleModelServer release '$($release.tag_name)' is not a published vX.Y.Z release." }
$version = $Matches[1]
$file = "SimpleModelServer-Setup-$version.exe"
$installerAsset = $release.assets | Where-Object { $_.name -eq $file } | Select-Object -First 1
$sumsAsset = $release.assets | Where-Object { $_.name -eq 'SHA256SUMS.txt' } | Select-Object -First 1
if (-not $installerAsset -or -not $sumsAsset) { throw "release $($release.tag_name) has no $file and SHA256SUMS.txt." }

New-Item -ItemType Directory -Path $Destination -Force | Out-Null
$sumsPath = Join-Path $Destination 'SHA256SUMS.txt'
Invoke-WebRequest -Uri $sumsAsset.browser_download_url -OutFile $sumsPath -UseBasicParsing -Headers $headers
$line = Get-Content -LiteralPath $sumsPath | Where-Object { $_ -match "\s\*?$([regex]::Escape($file))$" } | Select-Object -First 1
if (-not $line) { throw "SHA256SUMS.txt has no entry for $file." }
$expected = ($line -split '\s+')[0].ToUpperInvariant()

$path = Join-Path $Destination $file
Invoke-WebRequest -Uri $installerAsset.browser_download_url -OutFile $path -UseBasicParsing -Headers $headers
$actual = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
if ($actual -ne $expected) {
    Remove-Item -LiteralPath $path -Force
    throw "SimpleModelServer installer hash $actual does not match SHA256SUMS.txt ($expected)."
}

[pscustomobject]@{ version = $version; file = $file; url = $installerAsset.browser_download_url; sha256 = $expected } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Destination 'latest.json') -Encoding ascii
Write-Output $path
