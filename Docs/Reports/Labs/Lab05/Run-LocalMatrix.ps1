param(
    [string]$PlayerPath = 'Builds/Laboratory/PudgeLoad.exe',
    [ValidateSet('all', 'distance', 'grid')][string[]]$Modes = @('all', 'distance', 'grid'),
    [ValidateSet(10, 25, 50, 100)][int]$TargetCount = 100,
    [int]$Seed = 12345,
    [ValidateSet(10, 20, 30, 60)][int]$SendRate = 30,
    [ValidateSet('float', 'half')][string]$Packing = 'float',
    [ValidateRange(30, 600)][int]$ClientSeconds = 230,
    [string]$LogDirectory = 'Temp/LoadMatrix'
)

$ErrorActionPreference = 'Stop'
$player = (Resolve-Path -LiteralPath $PlayerPath).Path
$logs = [IO.Path]::GetFullPath($LogDirectory)
New-Item -ItemType Directory -Force -Path $logs | Out-Null
foreach ($mode in $Modes) {
    $processes = @()
    try {
        Write-Output "Starting ${mode}: dedicated server + 10 separate clients, targets=$TargetCount seed=$Seed"
        $common = @('-batchmode', '-nographics', '--loadlab-count', $TargetCount, '--loadlab-seed', $Seed,
            '--loadlab-aoi', $mode, '--loadlab-route', 'on', '--loadlab-hz', $SendRate, '--loadlab-packing', $Packing)
        $serverLog = Join-Path $logs ($mode + '-server.log')
        $serverArgs = $common + @('--loadlab-role', 'server', '--loadlab-duration', ($ClientSeconds + 15), '-logFile', ('"' + $serverLog + '"'))
        $processes += Start-Process -FilePath $player -ArgumentList $serverArgs -WindowStyle Hidden -PassThru
        Start-Sleep -Seconds 3
        foreach ($index in 1..10) {
            $clientLog = Join-Path $logs ($mode + '-client-' + $index + '.log')
            $clientArgs = $common + @('--loadlab-role', 'client', '--loadlab-duration', $ClientSeconds, '-logFile', ('"' + $clientLog + '"'))
            $processes += Start-Process -FilePath $player -ArgumentList $clientArgs -WindowStyle Hidden -PassThru
            Start-Sleep -Milliseconds 250
        }
        $processes | Select-Object Id, ProcessName | Export-Csv -LiteralPath (Join-Path $logs ($mode + '-processes.csv')) -NoTypeInformation
        $deadline = [DateTime]::UtcNow.AddSeconds($ClientSeconds + 40)
        while (@($processes | Where-Object { -not $_.HasExited }).Count -gt 0) {
            if ([DateTime]::UtcNow -gt $deadline) { throw 'Local run exceeded its time limit.' }
            Start-Sleep -Seconds 1
        }
        foreach ($process in $processes) {
            $process.WaitForExit()
            if ($process.ExitCode -ne 0) { throw "Player process $($process.Id) failed: $($process.ExitCode)" }
        }
        Write-Output "Completed $mode. CSV files are in the Player persistentDataPath/LoadReports; these exit codes alone do not prove complete measurements."
    } finally {
        foreach ($process in $processes) {
            if (-not $process.HasExited) {
                $current = Get-Process -Id $process.Id -ErrorAction SilentlyContinue
                if ($current -and $current.Path -eq $player) { Stop-Process -Id $process.Id }
            }
        }
    }
}
