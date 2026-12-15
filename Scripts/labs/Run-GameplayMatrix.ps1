param(
    [ValidateSet('smoke', 'prediction', 'combat', 'reconnect')][string]$Series = 'smoke',
    [string]$PlayerPath = 'Builds/LaboratoryGameplay/PudgeLaboratory.exe',
    [ValidateRange(1, 4)][int]$ParallelCases = 2,
    [ValidateRange(0, 100)][int]$CaseLimit = 0
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$player = (Resolve-Path -LiteralPath (Join-Path $projectRoot $PlayerPath)).Path
$destination = Join-Path $projectRoot ('Artifacts/laboratory-completion/gameplay-' + $Series)
$reports = Join-Path $env:USERPROFILE 'AppData/LocalLow/Splittech/Pudge Wars AR/NetworkReports'
New-Item -ItemType Directory -Force -Path $destination | Out-Null
$configurations = @()

if ($Series -eq 'prediction') {
    foreach ($prediction in @('on', 'off')) {
        foreach ($rtt in @(0, 100, 200)) {
            foreach ($rate in @(10, 20, 30)) {
                $configurations += [pscustomobject]@{ Scenario='movement'; Prediction=$prediction; Rtt=$rtt; Input=$rate; Snapshot=30; Loss=0; Weapon='projectile'; Duration=220 }
                if ($rate -ne 30) {
                    $configurations += [pscustomobject]@{ Scenario='movement'; Prediction=$prediction; Rtt=$rtt; Input=30; Snapshot=$rate; Loss=0; Weapon='projectile'; Duration=220 }
                }
            }
        }
        $configurations += [pscustomobject]@{ Scenario='movement'; Prediction=$prediction; Rtt=100; Input=30; Snapshot=30; Loss=5; Weapon='projectile'; Duration=220 }
    }
} elseif ($Series -eq 'combat') {
    foreach ($weapon in @('projectile', 'instant', 'rewind')) {
        foreach ($rtt in @(0, 100, 300)) {
            $configurations += [pscustomobject]@{ Scenario='combat'; Prediction='on'; Rtt=$rtt; Input=30; Snapshot=30; Loss=0; Weapon=$weapon; Duration=220 }
        }
    }
} else {
    $scenario = 'movement'
    $duration = 15
    if ($Series -eq 'reconnect') { $scenario = 'reconnect'; $duration = 55 }
    $configurations += [pscustomobject]@{ Scenario=$scenario; Prediction='on'; Rtt=0; Input=30; Snapshot=30; Loss=0; Weapon='projectile'; Duration=$duration }
}
if ($CaseLimit -gt 0) { $configurations = @($configurations | Select-Object -First $CaseLimit) }

$allProcesses = @()
$allStartedUtc = [DateTime]::UtcNow;
try {
    for ($batch = 0; $batch -lt $configurations.Count; $batch += $ParallelCases) {
        $active = @()
        for ($offset = 0; $offset -lt $ParallelCases -and $batch + $offset -lt $configurations.Count; $offset++) {
            $index = $batch + $offset
            $configuration = $configurations[$index]
            $name = '{0:D2}-{1}-{2}-rtt{3}-input{4}-snap{5}-loss{6}' -f $index,$configuration.Weapon,$configuration.Prediction,$configuration.Rtt,$configuration.Input,$configuration.Snapshot,$configuration.Loss
            $caseDirectory = Join-Path $destination $name
            New-Item -ItemType Directory -Force -Path $caseDirectory | Out-Null
            $startedUtc = [DateTime]::UtcNow
            $common = @('-batchmode', '-nographics', '--lab', '--lab-prediction', $configuration.Prediction,
                '--lab-input-hz', $configuration.Input, '--lab-snapshot-hz', $configuration.Snapshot,
                '--lab-rtt-ms', $configuration.Rtt, '--lab-loss-percent', $configuration.Loss,
                '--lab-weapon', $configuration.Weapon, '--lab-route', 'off',
                '--lab-auto-port', (17777 + $offset), '--lab-auto-scenario', $configuration.Scenario,
                '--lab-auto-duration', $configuration.Duration, '--lab-auto-output', ('"' + $caseDirectory + '"'))
            if ($configuration.Scenario -eq 'movement') {
                $routeIndex = [Array]::IndexOf($common, '--lab-route')
                $common[$routeIndex + 1] = 'on'
            }
            $hostArguments = $common + @('--lab-auto-role', 'host', '-logFile', ('"' + (Join-Path $caseDirectory 'host.log') + '"'))
            $hostProcess = Start-Process -FilePath $player -ArgumentList $hostArguments -WindowStyle Hidden -PassThru
            $allProcesses += $hostProcess
            Start-Sleep -Seconds 3
            $clientArguments = $common + @('--lab-auto-role', 'client', '-logFile', ('"' + (Join-Path $caseDirectory 'client.log') + '"'))
            $clientProcess = Start-Process -FilePath $player -ArgumentList $clientArguments -WindowStyle Hidden -PassThru
            $allProcesses += $clientProcess
            $active += [pscustomobject]@{ Directory=$caseDirectory; Configuration=$configuration; StartedUtc=$startedUtc; Host=$hostProcess; Client=$clientProcess; Port=(17777 + $offset) }
            Write-Output "Started $Series $name"
        }

        $deadline = [DateTime]::UtcNow.AddSeconds(400)
        while (@($active | Where-Object { -not $_.Host.HasExited -or -not $_.Client.HasExited }).Count -gt 0) {
            if ([DateTime]::UtcNow -gt $deadline) { throw 'Gameplay batch exceeded its time limit.' }
            Start-Sleep -Seconds 1
        }
        foreach ($case in $active) {
            $case.Host.WaitForExit()
            $case.Client.WaitForExit()
            $case | Select-Object Configuration,StartedUtc,Port,@{n='HostExit';e={$_.Host.ExitCode}},@{n='ClientExit';e={$_.Client.ExitCode}} |
                ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $case.Directory 'run.json') -Encoding UTF8
            if ($case.Host.ExitCode -ne 0 -or $case.Client.ExitCode -ne 0) {
                throw "Gameplay processes failed in $($case.Directory): host=$($case.Host.ExitCode), client=$($case.Client.ExitCode)"
            }
            Write-Output "Completed $($case.Directory)"
        }
    }
} finally {
    foreach ($process in $allProcesses) {
        if (-not $process.HasExited) {
            $current = Get-Process -Id $process.Id -ErrorAction SilentlyContinue
            if ($current -and $current.Path -eq $player) { Stop-Process -Id $process.Id }
        }
    }
    if ($configurations.Count -gt 0 -and (Test-Path -LiteralPath $reports) -and $startedUtc) {
        $rawDirectory = Join-Path $destination 'raw'
        New-Item -ItemType Directory -Force -Path $rawDirectory | Out-Null
        Get-ChildItem -LiteralPath $reports -Filter '*.csv' |
            Where-Object { $_.LastWriteTimeUtc -ge $allStartedUtc } |
            ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $rawDirectory }
    }
}
