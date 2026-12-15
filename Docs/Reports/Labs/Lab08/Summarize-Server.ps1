param(
    [Parameter(Mandatory = $true)][string]$InputDirectory,
    [string]$OutputPath = 'server-summary.csv'
)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture
$runs = foreach ($file in Get-ChildItem -LiteralPath $InputDirectory -Filter '*.csv' -Recurse) {
    $records = @(Import-Csv -LiteralPath $file.FullName)
    if ($records.Count -lt 2 -or $records[0].role -ne 'server' -or -not $records[0].send_rate) { continue }
    $first = $records[0]
    $last = $records[-1]
    [pscustomobject]@{
        key = @($first.build_guid, $first.seed, $first.targets, $first.aoi, $first.radius,
            $first.rebuild_interval_s, $first.send_rate, $first.packing) -join '|'
        records = $records
        seconds = [double]::Parse($last.elapsed_s, $culture) - [double]::Parse($first.elapsed_s, $culture)
        ticks = [double]::Parse($last.server_tick, $culture) - [double]::Parse($first.server_tick, $culture)
    }
}
if (@($runs).Count -eq 0) { throw 'No server load measurements found.' }
$summary = foreach ($group in $runs | Group-Object key) {
    $samples = @($group.Group | ForEach-Object { $_.records })
    $first = $samples[0]
    $tickSum = ($group.Group | Measure-Object ticks -Sum).Sum
    $secondsSum = ($group.Group | Measure-Object seconds -Sum).Sum
    if ($secondsSum -le 0) { throw 'Invalid server capture duration.' }
    $publishMean = ($samples | ForEach-Object {
        [double]::Parse($_.publication_hz, $culture)
    } | Measure-Object -Average).Average
    $packingMaximum = ($samples | ForEach-Object {
        [double]::Parse($_.packing_error_units, $culture)
    } | Measure-Object -Maximum).Maximum
    [pscustomobject]@{
        build_guid = $first.build_guid
        targets = $first.targets
        send_rate = $first.send_rate
        packing = $first.packing
        aoi = $first.aoi
        simulation_hz = ($tickSum / $secondsSum).ToString('0.######', $culture)
        publication_hz = $publishMean.ToString('0.######', $culture)
        max_sampled_packing_error = $packingMaximum.ToString('0.######', $culture)
    }
}
$summary | Export-Csv -LiteralPath $OutputPath -NoTypeInformation -Encoding UTF8
Write-Output $OutputPath
