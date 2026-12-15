param(
    [Parameter(Mandatory = $true)][string]$InputDirectory,
    [string]$OutputPath = 'load-summary.csv'
)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture
function Mean($values) {
    $valid = @($values | ForEach-Object {
        $number = 0.0
        if ([double]::TryParse($_, [Globalization.NumberStyles]::Float, $culture, [ref]$number) -and
            -not [double]::IsNaN($number) -and -not [double]::IsInfinity($number)) { $number }
    })
    if ($valid.Count -eq 0) { return 'N/A' }
    return (($valid | Measure-Object -Average).Average).ToString('0.######', $culture)
}
$rows = @()
foreach ($file in Get-ChildItem -LiteralPath $InputDirectory -Filter '*.csv' -Recurse) {
    $values = @(Import-Csv -LiteralPath $file.FullName)
    if ($values.Count -gt 0 -and $values[0].role -eq 'client' -and $values[0].aoi -and $values[0].send_rate) {
        $rows += $values
    }
}
if ($rows.Count -eq 0) { throw 'No separate-client load measurements found.' }

$summary = foreach ($group in $rows | Group-Object build_guid, seed, targets, aoi, radius, rebuild_interval_s, send_rate, packing) {
    $first = $group.Group[0]
    $runs = @($group.Group | Group-Object run_id)
    $complete = $runs.Count -eq 10
    foreach ($run in $runs) {
        $repeats = @($run.Group | Group-Object repeat)
        if ($repeats.Count -ne 3) { $complete = $false }
        foreach ($repeat in $repeats) {
            $duration = ($repeat.Group | ForEach-Object {
                [double]::Parse($_.elapsed_s, $culture)
            } | Measure-Object -Maximum).Maximum
            if ($duration -lt 60) { $complete = $false }
        }
    }
    if (@($group.Group | Where-Object { $_.connections -ne '10' }).Count -gt 0) { $complete = $false }
    $bytes = @($group.Group | ForEach-Object { [double]::Parse($_.bytes_in_s, $culture) })
    $observed = @($group.Group | ForEach-Object { [double]::Parse($_.observed_targets, $culture) })
    [pscustomobject]@{
        build_guid = $first.build_guid
        seed = $first.seed
        targets = $first.targets
        aoi = $first.aoi
        radius = $first.radius
        rebuild_interval_s = $first.rebuild_interval_s
        send_rate = $first.send_rate
        packing = $first.packing
        client_runs = $runs.Count
        complete = $complete
        mean_fps = Mean $group.Group.fps
        mean_main_thread_ms = Mean $group.Group.cpu_main_thread_ms
        mean_gc_bytes_frame = Mean $group.Group.gc_alloc_bytes_frame
        mean_payload_bytes_in_s = Mean $group.Group.transport_bytes_in_s
        mean_transport_batches_in_s = Mean $group.Group.transport_batches_in_s
        mean_rtt_ms = Mean $group.Group.rtt_ms
        mean_target_snapshots_in_s = Mean $group.Group.target_snapshots_in_s
        mean_bytes_in_s = (($bytes | Measure-Object -Average).Average).ToString('0.######', $culture)
        mean_observed_targets = (($observed | Measure-Object -Average).Average).ToString('0.######', $culture)
        baseline_over_variant = 'N/A'
        reduction_percent = 'N/A'
    }
}
foreach ($row in $summary) {
    $baseline = @($summary | Where-Object {
        $_.aoi -eq 'All' -and $_.packing -eq 'False' -and $_.send_rate -eq $row.send_rate -and $_.build_guid -eq $row.build_guid -and $_.seed -eq $row.seed -and
        $_.targets -eq $row.targets -and $_.radius -eq $row.radius -and $_.rebuild_interval_s -eq $row.rebuild_interval_s
    })
    $rate = [double]::Parse($row.mean_bytes_in_s, $culture)
    if ($row.complete -and $baseline.Count -eq 1 -and $baseline[0].complete -and $rate -gt 0) {
        $baselineRate = [double]::Parse($baseline[0].mean_bytes_in_s, $culture)
        $row.baseline_over_variant = ($baselineRate / $rate).ToString('0.###', $culture)
        if ($baselineRate -gt 0) {
            $row.reduction_percent = ((1 - $rate / $baselineRate) * 100).ToString('0.###', $culture)
        }
    }
}
$summary | Export-Csv -LiteralPath $OutputPath -NoTypeInformation -Encoding UTF8
Write-Output $OutputPath
