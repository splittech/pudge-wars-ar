param([Parameter(Mandatory = $true)][string]$InputDirectory)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture
$results = foreach ($directory in Get-ChildItem -LiteralPath $InputDirectory -Directory) {
    $serverPath = Join-Path $directory.FullName 'server.csv'
    if (-not (Test-Path -LiteralPath $serverPath)) { continue }
    $snapshots = New-Object 'System.Collections.Generic.Dictionary[string,string]'
    $serverReader = [IO.File]::OpenText($serverPath)
    try {
        $serverReader.ReadLine() | Out-Null
        while (($line = $serverReader.ReadLine()) -ne $null) {
            $fields = $line.Split(',')
            $snapshots[$fields[1] + '|' + $fields[2] + '|' + $fields[3]] = $fields[5] + ',' + $fields[6]
        }
    } finally { $serverReader.Dispose() }

    $samples = 0
    $mismatches = 0
    $missing = 0
    $returns = 0
    $ownFailures = 0
    $maximumWorldError = 0.0
    $lateFirstTime = 0.0
    $previousFirstTime = 0.0
    $clients = @(Get-ChildItem -LiteralPath $directory.FullName -Filter 'client-*.csv')
    foreach ($client in $clients) {
        $rows = @(Import-Csv -LiteralPath $client.FullName)
        if ($client.BaseName -eq 'client-10' -and $rows.Count -gt 0) {
            $lateFirstTime = [double]::Parse($rows[0].network_time, $culture)
        } elseif ($rows.Count -gt 0) {
            $previousFirstTime = [Math]::Max($previousFirstTime, [double]::Parse($rows[0].network_time, $culture))
        }
        foreach ($row in $rows) {
            $samples++
            $key = $row.network_time + '|' + $row.index + '|' + $row.initial
            if (-not $snapshots.ContainsKey($key)) { $missing++; continue }
            $expected = $snapshots[$key].Split(',')
            $x = [double]::Parse($row.x, $culture)
            $y = [double]::Parse($row.y, $culture)
            if ([Math]::Abs($x - [double]::Parse($expected[0], $culture)) -gt 0.00001 -or
                [Math]::Abs($y - [double]::Parse($expected[1], $culture)) -gt 0.00001 -or
                [double]::Parse($row.local_error, $culture) -gt 0.00001) { $mismatches++ }
            if ($row.reappeared -eq 'True') { $returns++ }
            if ($row.initial -eq 'False' -and $row.own_visible -ne 'True') { $ownFailures++ }
            $pose = [int]$row.pose
            if ($pose -gt 0) {
                $angle = $pose * 17 * [Math]::PI / 180
                $scale = 0.02 * ($pose + 1)
                $expectedX = $pose * 3 + ([Math]::Cos($angle) * $x + [Math]::Sin($angle) * $y) * $scale
                $expectedY = $pose + 0.5 * $scale
                $expectedZ = -$pose * 2 + (-[Math]::Sin($angle) * $x + [Math]::Cos($angle) * $y) * $scale
                $dx = [double]::Parse($row.world_x, $culture) - $expectedX
                $dy = [double]::Parse($row.world_y, $culture) - $expectedY
                $dz = [double]::Parse($row.world_z, $culture) - $expectedZ
                $maximumWorldError = [Math]::Max($maximumWorldError, [Math]::Sqrt($dx*$dx + $dy*$dy + $dz*$dz))
            }
        }
    }
    $simulation = @(Import-Csv -LiteralPath (Join-Path $directory.FullName 'simulation.csv'))
    $movingTargets = 0
    foreach ($target in $simulation | Group-Object index) {
        $first = $target.Group[0]
        $last = $target.Group[-1]
        if ($first.x -ne $last.x -or $first.y -ne $last.y) { $movingTargets++ }
    }
    $processes = @(Import-Csv -LiteralPath (Join-Path $directory.FullName 'processes.csv'))
    $success = $clients.Count -eq 10 -and $samples -gt 0 -and $mismatches -eq 0 -and $missing -eq 0 -and
        $ownFailures -eq 0 -and $maximumWorldError -lt 0.0001 -and $lateFirstTime - $previousFirstTime -ge 0.25 -and
        $movingTargets -eq 100 -and $processes.Count -eq 11 -and
        @($processes | Where-Object ExitCode -NE '0').Count -eq 0 -and
        ($directory.Name -eq 'all' -or $returns -gt 0)
    [pscustomobject]@{
        mode=$directory.Name; passed=$success; clients=$clients.Count; samples=$samples
        missing_server_snapshots=$missing; coordinate_mismatches=$mismatches; returned_targets=$returns
        own_visibility_failures=$ownFailures; maximum_world_error=$maximumWorldError
        late_first_network_time=$lateFirstTime; moving_simulation_targets=$movingTargets
        late_delay_after_previous_clients=($lateFirstTime - $previousFirstTime)
    }
}
$results | Export-Csv -LiteralPath (Join-Path $InputDirectory 'acceptance-summary.csv') -NoTypeInformation
$results | Format-Table
if (@($results).Count -ne 3 -or @($results | Where-Object passed -NE $true).Count -gt 0) {
    throw 'Load acceptance is incomplete or failed; do not close L05-08.'
}
