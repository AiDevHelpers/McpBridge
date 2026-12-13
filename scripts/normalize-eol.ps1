# Normalizes working-tree CRLF to LF for tracked files whose index copy is LF.
# Run by the full gate before dotnet format, so format --verify-no-changes is not
# failed by line endings a checkout (core.autocrlf) wrote back as CRLF.
try {
    $repoRoot = Split-Path -Parent $PSScriptRoot
    $roots = @($repoRoot)
    $subs = git -C $repoRoot submodule foreach --quiet --recursive 'echo $displaypath' 2>$null
    foreach ($s in $subs) { if ($s) { $roots += (Join-Path $repoRoot $s) } }
    $changed = 0
    foreach ($root in $roots) {
        $files = git -C $root ls-files --eol | Where-Object { $_ -match '^i/lf\s+w/crlf' } | ForEach-Object { ($_ -split "`t", 2)[1] }
        foreach ($f in $files) {
            $path = Join-Path $root $f
            $text = [System.IO.File]::ReadAllText($path)
            $new = $text -replace "`r`n", "`n"
            if ($new -ne $text) {
                [System.IO.File]::WriteAllText($path, $new, [System.Text.UTF8Encoding]::new($false))
                $changed++
            }
        }
    }
    Write-Output "normalize-eol: converted $changed file(s) to LF"
    exit 0
}
catch {
    Write-Error "normalize-eol failed: $($_.Exception.Message)"
    Read-Host "Press Enter to exit"
    exit 1
}