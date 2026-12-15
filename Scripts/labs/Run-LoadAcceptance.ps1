param(
    [string]$PlayerPath = 'Builds/Laboratory/PudgeLoad.exe',
    [ValidateSet('all', 'distance', 'grid')][string[]]$Modes = @('all', 'distance', 'grid')
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$player = (Resolve-Path -LiteralPath (Join-Path $projectRoot $PlayerPath)).Path
$output = Join-Path $projectRoot ('Artifacts/laboratory-completion/load-acceptance/' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmss'))
foreach ($mode in $Modes) {
    $directory = Join-Path $output $mode
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    $processes = @()
    try {
        $common = @('-batchmode', '-nographics', '--loadlab-count', '100', '--loadlab-seed', '12345',
            '--loadlab-aoi', $mode, '--loadlab-route', 'on', '--loadlab-hz', '30', '--loadlab-packing', 'float',
            '--loadaccept-output', ('"' + $directory + '"'))
        $serverArguments = $common + @('--loadlab-role', 'server', '--loadlab-duration', '140', '--loadaccept-name', 'server', '-logFile', ('"' + (Join-Path $directory 'server.log') + '"'))
        $processes += Start-Process -FilePath $player -ArgumentList $serverArguments -WindowStyle Hidden -PassThru
        Start-Sleep -Seconds 3
        foreach ($index in 1..10) {
            if ($index -eq 10) { Start-Sleep -Seconds 20 }
            $duration = 120
            if ($index -eq 10) { $duration = 95 }
            $name = 'client-' + $index
            $clientArguments = $common + @('--loadlab-role', 'client', '--loadlab-duration', $duration,
                '--loadaccept-name', $name, '--loadaccept-pose', $index, '-logFile', ('"' + (Join-Path $directory ($name + '.log')) + '"'))
            $processes += Start-Process -FilePath $player -ArgumentList $clientArguments -WindowStyle Hidden -PassThru
            Start-Sleep -Milliseconds 200
        }
        Write-Output "Load acceptance started: $mode, late client 10, ten distinct ArenaRoot poses"
        $deadline = [DateTime]::UtcNow.AddSeconds(170)
        while (@($processes | Where-Object { -not $_.HasExited }).Count -gt 0) {
            if ([DateTime]::UtcNow -gt $deadline) { throw 'Load acceptance exceeded time limit.' }
            Start-Sleep -Seconds 1
        }
        foreach ($process in $processes) {
            $process.WaitForExit()
            if ($process.ExitCode -ne 0) { throw "Load process failed: $($process.Id), code=$($process.ExitCode)" }
        }
        $processes | Select-Object Id,ExitCode | Export-Csv -LiteralPath (Join-Path $directory 'processes.csv') -NoTypeInformation
        Write-Output "Load acceptance finished: $directory"
    } finally {
        foreach ($process in $processes) {
            if (-not $process.HasExited) {
                $current = Get-Process -Id $process.Id -ErrorAction SilentlyContinue
                if ($current -and $current.Path -eq $player) { Stop-Process -Id $process.Id }
            }
        }
    }
}
