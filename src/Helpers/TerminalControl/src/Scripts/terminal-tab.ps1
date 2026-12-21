# Runs inside one Windows Terminal tab for an AiDevHelpers standard session.
# Reads "<id> <command>" lines from the command pipe (the host is the server), runs each command,
# and writes to the stdout pipe (the host is the server):
#   plain output lines                    -> stdout for the current command
#   __AIDEVHELPERS_ERR__ <id> <text>        -> error records, in order with stdout
#   __AIDEVHELPERS_END__ <id> <exitcode>    -> end of the command
# The reserved command "__AIDEVHELPERS_CLOSE__" ends the loop, which closes the wt tab.
param(
    [Parameter(Mandatory)][string]$StdoutPipe,
    [Parameter(Mandatory)][string]$CommandPipe
)

$ErrorActionPreference = 'Continue'
$endMarker = '__AIDEVHELPERS_END__'
$errorMarker = '__AIDEVHELPERS_ERR__'
$closeCommand = '__AIDEVHELPERS_CLOSE__'

# Output pipe is created by the host (server side); this tab connects as a client.
$outClient = [System.IO.Pipes.NamedPipeClientStream]::new('.', $StdoutPipe, [System.IO.Pipes.PipeDirection]::Out)
$outClient.Connect(60000)
$outW = [System.IO.StreamWriter]::new($outClient)
$outW.AutoFlush = $true
$outW.NewLine = "`n"

# Command pipe is created by the host (server side); this tab connects as a client.
$cmdClient = [System.IO.Pipes.NamedPipeClientStream]::new('.', $CommandPipe, [System.IO.Pipes.PipeDirection]::In)
$cmdClient.Connect(60000)
$cmdReader = [System.IO.StreamReader]::new($cmdClient)

# The window shows what the host runs, so a quiet tab is never mistaken for a stuck one.
Write-Host 'AiDevHelpers terminal tab ready. Commands from the host appear below.'

while ($null -ne ($line = $cmdReader.ReadLine())) {
    $space = $line.IndexOf(' ')
    if ($space -lt 1) { continue }

    $id = $line.Substring(0, $space)
    $command = $line.Substring($space + 1)

    if ($command -eq $closeCommand) {
        Write-Host 'Closing tab.'
        $outW.WriteLine("$endMarker $id 0")
        break
    }

    Write-Host "PS> $command" -ForegroundColor Cyan
    $global:LASTEXITCODE = 0
    $failed = $false
    try {
        & ([scriptblock]::Create($command)) 2>&1 | ForEach-Object {
            if ($_ -is [System.Management.Automation.ErrorRecord]) {
                # Error text must stay on one line so the protocol framing holds.
                $text = ($_.ToString() -replace '[\r\n]+', ' | ')
                Write-Host $text -ForegroundColor Red
                $outW.WriteLine("$errorMarker $id $text")
            }
            else {
                Write-Host ([string]$_)
                $outW.WriteLine([string]$_)
            }
        }
    }
    catch {
        $failed = $true
        $text = ($_.ToString() -replace '[\r\n]+', ' | ')
        Write-Host $text -ForegroundColor Red
        $outW.WriteLine("$errorMarker $id $text")
    }

    if ($failed) { $code = 1 }
    elseif ($global:LASTEXITCODE -is [int] -and $global:LASTEXITCODE -ne 0) { $code = $global:LASTEXITCODE }
    else { $code = 0 }

    Write-Host "[exit $code]"
    $outW.WriteLine("$endMarker $id $code")
}

$cmdReader.Dispose()
$cmdClient.Dispose()
$outW.Dispose()
$outClient.Dispose()
