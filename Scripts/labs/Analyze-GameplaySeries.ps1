param(
    [Parameter(Mandatory = $true)][string]$InputDirectory,
    [ValidateSet('prediction', 'combat')][string]$Series = 'prediction',
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture
if (-not $OutputPath) { $OutputPath = Join-Path $InputDirectory 'acceptance-summary.csv' }

function Metric($Rows, [string]$Name) {
    $values = @($Rows | ForEach-Object {
        $number = 0.0
        if ([double]::TryParse($_.$Name, [Globalization.NumberStyles]::Float, $culture, [ref]$number) -and
            -not [double]::IsNaN($number) -and -not [double]::IsInfinity($number)) { $number }
    } | Sort-Object)
    if ($values.Count -eq 0) { return [pscustomobject]@{ Mean='N/A'; P95='N/A'; Max='N/A'; Count=0 } }
    return [pscustomobject]@{
        Mean=($values | Measure-Object -Average).Average
        P95=$values[[Math]::Max(0, [int][Math]::Ceiling($values.Count * 0.95) - 1)]
        Max=$values[-1]
        Count=$values.Count
    }
}

$summary = foreach ($case in Get-ChildItem -LiteralPath $InputDirectory -Directory | Where-Object Name -ne 'raw') {
    $runPath = Join-Path $case.FullName 'run.json'
    if (-not (Test-Path -LiteralPath $runPath)) { throw "Missing completed run: $runPath" }
    $run = Get-Content -LiteralPath $runPath -Raw | ConvertFrom-Json
    $records = @()
    $inputs = @()
    $runIds = @(Select-String -LiteralPath (Join-Path $case.FullName 'client.log') -Pattern 'Network CSV:.*?(\d{8}T\d{6}_[a-z0-9]+)_repeat\d+\.csv' |
        ForEach-Object { $_.Matches[0].Groups[1].Value } | Select-Object -Unique)
    if ($runIds.Count -ne 1) { throw "Expected exactly one capture for $($case.Name), found $($runIds.Count)." }
    $runId = $runIds[0]
    $complete = $run.HostExit -eq 0 -and $run.ClientExit -eq 0
    foreach ($repeat in 1..3) {
        $file = Join-Path $InputDirectory "raw/${runId}_repeat$repeat.csv"
        if (-not (Test-Path -LiteralPath $file)) { throw "Missing capture: $file" }
        $rows = @(Import-Csv -LiteralPath $file)
        $complete = $complete -and $rows.Count -gt 0
        if ($rows.Count -eq 0) { continue }
        $complete = $complete -and ($rows | Where-Object role -ne 'client').Count -eq 0
        $complete = $complete -and ($rows | Measure-Object -Property elapsed_s -Maximum).Maximum -ge 60
        $complete = $complete -and ($rows | Measure-Object -Property warmup_s -Minimum).Minimum -ge 10
        $records += $rows
        $inputFile = Join-Path $InputDirectory "raw/${runId}_repeat${repeat}_input.csv"
        if (Test-Path -LiteralPath $inputFile) { $inputs += @(Import-Csv -LiteralPath $inputFile) }
    }
    if ($records.Count -eq 0) { throw "No measurements: $($case.Name)" }
    $first = $records[0]
    $config = @($records | Select-Object scenario,build_guid,protocol,commit,prediction,configured_rtt_ms,configured_loss_percent,input_send_rate,snapshot_send_rate -Unique)
    $complete = $complete -and $config.Count -eq 1
    $states = @(Import-Csv -LiteralPath (Join-Path $case.FullName 'client-state.csv'))
    $builds = @($states.build_guid | Select-Object -Unique)
    $complete = $complete -and $builds.Count -eq 1 -and $builds[0] -eq $first.build_guid
    $predictionError = Metric $records 'error_units'
    $rtt = Metric $records 'rtt_ms'
    $latency = Metric $inputs 'input_to_view_ms'
    $inputRate = Metric $records 'input_packets_hz'
    $snapshotRate = Metric $records 'snapshots_hz'
    $tickRate = Metric $records 'observed_tick_hz'
    $corrections = Metric $records 'corrections_s'
    $bytes = Metric $records 'mirror_bytes_in_s'
    $attempts = 0
    $accepted = 0
    $hits = 0
    $rejected = 0
    $counterSource = 'N/A'
    if ($Series -eq 'combat') {
        if (@($states | Where-Object hook_level -ne '0').Count -gt 0) { throw "Upgrades contaminate comparison: $($case.Name)" }
        if ($first.weapon_mode -ne 'Projectile') {
            foreach ($group in $records | Group-Object repeat) {
                $window = @($group.Group)
                $attempts += [int]$window[-1].harpoon_attempts - [int]$window[0].harpoon_attempts
                $accepted += [int]$window[-1].harpoon_accepted - [int]$window[0].harpoon_accepted
                $hits += [int]$window[-1].harpoon_hits - [int]$window[0].harpoon_hits
                $rejected += [int]$window[-1].harpoon_rejected - [int]$window[0].harpoon_rejected
            }
            $counterSource = 'client-observed cumulative counter differences per repeat'
        } else {
            $events = @(Import-Csv -LiteralPath (Join-Path $case.FullName 'client-events.csv'))
            $localId = ($states | Select-Object -Last 1).local_id
            foreach ($group in $records | Group-Object repeat) {
                $window = @($group.Group)
                $start = [double]::Parse($window[0].network_time, $culture)
                $end = [double]::Parse($window[-1].network_time, $culture)
                $during = @($events | Where-Object {
                    $time = [double]::Parse($_.network_time, $culture)
                    $_.player_id -eq $localId -and $time -gt $start -and $time -le $end
                })
                $responses = @($during | Where-Object event -eq 'Throw')
                $accepted += @($responses | Where-Object accepted -eq 'True').Count
                $rejected += @($responses | Where-Object accepted -eq 'False').Count
                $hits += @($during | Where-Object event -eq 'HookHit').Count
                $stateWindow = @($states | Where-Object {
                    $time = [double]::Parse($_.network_time, $culture)
                    $_.player_id -eq $localId -and $time -ge $start -and $time -le $end
                })
                if ($stateWindow.Count -lt 2) { throw 'Insufficient projectile intent samples.' }
                $attempts += [int]$stateWindow[-1].throw_attempts - [int]$stateWindow[0].throw_attempts
            }
            $counterSource = 'actual TargetActionResult/HookHit events; sampled intent count differences'
            $complete = $complete -and ($accepted + $rejected) -gt 0
        }
    }
    [pscustomobject]@{
        case=$case.Name; complete=$complete; run_id=$runId; build_guid=$first.build_guid; source_commit=$first.commit
        protocol=$first.protocol; weapon=$first.weapon_mode; prediction=$first.prediction
        configured_rtt_ms=$first.configured_rtt_ms; configured_loss_percent=$first.configured_loss_percent
        input_hz=$first.input_send_rate; snapshot_hz=$first.snapshot_send_rate; samples=$records.Count; repeats=3
        actual_rtt_mean_ms=$rtt.Mean; actual_rtt_p95_ms=$rtt.P95
        error_mean_units=$predictionError.Mean; error_p95_units=$predictionError.P95; error_max_units=$predictionError.Max
        cpu_input_to_view_mean_ms=$latency.Mean; cpu_input_to_view_p95_ms=$latency.P95; input_samples=$latency.Count
        actual_input_hz=$inputRate.Mean; actual_snapshot_hz=$snapshotRate.Mean; actual_tick_hz=$tickRate.Mean
        corrections_per_s=$corrections.Mean; mirror_bytes_in_per_s=$bytes.Mean
        attempts=$attempts; accepted=$accepted; hits=$hits; rejected=$rejected; counter_source=$counterSource
    }
}
$summary | Export-Csv -LiteralPath $OutputPath -NoTypeInformation -Encoding UTF8
if (@($summary).Count -eq 0 -or @($summary | Where-Object complete -ne $true).Count -gt 0) {
    throw "Incomplete configurations. Inspect $OutputPath"
}
Write-Output "$(@($summary).Count) complete configurations: $OutputPath"
