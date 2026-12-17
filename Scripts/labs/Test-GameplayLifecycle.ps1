param(
    [Parameter(Mandatory = $true)][string]$InputDirectory,
    [ValidateSet('rematch', 'lobby')][string]$ResultsAction = 'rematch',
    [switch]$RequireEconomy,
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
if (-not $OutputPath) { $OutputPath = Join-Path $InputDirectory 'lifecycle-summary.csv' }
$summary = foreach ($case in Get-ChildItem -LiteralPath $InputDirectory -Directory | Where-Object Name -ne 'raw') {
    $run = Get-Content -LiteralPath (Join-Path $case.FullName 'run.json') -Raw | ConvertFrom-Json
    foreach ($role in @('host', 'client')) {
        $rows = @(Import-Csv -LiteralPath (Join-Path $case.FullName "$role-state.csv"))
        if ($rows.Count -eq 0 -or -not ($rows[0].PSObject.Properties.Name -contains 'list_kills')) {
            throw "Missing SyncList telemetry: $($case.Name)/$role"
        }
        # A phase transition and the periodic sampler can record the same complete snapshot twice.
        $rowCount = $rows.Count
        $rows = @($rows | Select-Object -Property * -Unique)
        $repeatedRows = $rowCount - $rows.Count
        $events = @(Import-Csv -LiteralPath (Join-Path $case.FullName "$role-events.csv"))
        $phases = @()
        foreach ($group in $rows | Group-Object realtime_s) {
            $phase = $group.Group[0].phase
            if ($phases.Count -eq 0 -or $phases[-1] -ne $phase) { $phases += $phase }
        }
        $path = $phases -join '>'
        $expected = 'Results>Countdown>Playing'
        if ($ResultsAction -eq 'lobby') { $expected = 'Results>Lobby' }
        $transition = $path.Contains($expected)
        $duplicates = @($rows | Group-Object realtime_s,player_id | Where-Object Count -ne 1).Count
        $measured = @($rows | Where-Object { $_.phase -eq 'Playing' -and $_.list_kills -ne 'N/A' })
        $mismatchRows = @($measured | Where-Object {
            $_.kills -ne $_.list_kills -or $_.deaths -ne $_.list_deaths -or $_.hits -ne $_.list_hits
        })
        $unresolved = 0
        $culture = [Globalization.CultureInfo]::InvariantCulture
        foreach ($sample in $mismatchRows) {
            $time = [double]::Parse($sample.realtime_s, $culture)
            $converged = @($rows | Where-Object {
                $nextTime = [double]::Parse($_.realtime_s, $culture)
                $_.player_id -eq $sample.player_id -and $_.epoch -eq $sample.epoch `
                    -and $nextTime -gt $time -and $nextTime -le $time + 2 `
                    -and $_.list_kills -eq $sample.kills -and $_.list_deaths -eq $sample.deaths `
                    -and $_.list_hits -eq $sample.hits
            })
            if ($converged.Count -eq 0) { $unresolved++ }
        }
        $reconnected = @($rows | Where-Object reconnect_verified -eq 'True').Count -gt 0
        $ids = @($rows.local_id | Select-Object -Unique)
        $builds = @($rows.build_guid | Select-Object -Unique)
        $purchases = @($events | Where-Object { $_.event -eq 'BuyUpgrade' -and $_.accepted -eq 'True' }).Count
        $kills = @($events | Where-Object { $_.event -eq 'KillNotice' -and $_.player_id -ne '0' }).Count
        $hits = @($events | Where-Object event -eq 'HookHit').Count
        $maximumLevel = ($rows | Measure-Object hook_level -Maximum).Maximum
        $resultsIndex = [Array]::IndexOf($rows.phase, 'Results')
        $reset = @()
        if ($resultsIndex -ge 0) {
            $reset = @($rows | Select-Object -Skip ($resultsIndex + 1) | Where-Object {
                $_.phase -eq 'Countdown' -or ($ResultsAction -eq 'lobby' -and $_.phase -eq 'Lobby')
            })
        }
        $resetInvalid = @($reset | Where-Object {
            $_.gold -ne '0' -or $_.hook_level -ne '0' -or $_.kills -ne '0' -or $_.deaths -ne '0' -or $_.hits -ne '0'
        }).Count
        $resetFinal = @($reset | Group-Object epoch,player_id | ForEach-Object { $_.Group[-1] })
        $resetFinalInvalid = @($resetFinal | Where-Object {
            $_.gold -ne '0' -or $_.hook_level -ne '0' -or $_.kills -ne '0' -or $_.deaths -ne '0' -or $_.hits -ne '0'
        }).Count
        $complete = $run.HostExit -eq 0 -and $run.ClientExit -eq 0 -and $transition -and $duplicates -eq 0 `
            -and $measured.Count -gt 0 -and $unresolved -eq 0 -and $ids.Count -eq 1 -and $builds.Count -eq 1 `
            -and $resetFinal.Count -gt 0 -and $resetFinalInvalid -eq 0
        if ($role -eq 'client') { $complete = $complete -and $reconnected }
        if ($RequireEconomy) {
            $complete = $complete -and $kills -gt 0 -and $maximumLevel -eq 4
            if ($role -eq 'client') { $complete = $complete -and $purchases -ge 4 }
        }
        [pscustomobject]@{
            case=$case.Name; role=$role; complete=$complete; phases=$path; build_guid=($builds -join ',')
            stable_local_id=($ids.Count -eq 1); reconnect_verified=$reconnected; duplicate_players=$duplicates
            identical_repeated_rows=$repeatedRows
            statistics_samples=$measured.Count; statistics_mismatches=$mismatchRows.Count; statistics_unresolved_after_2s=$unresolved
            reset_samples=$reset.Count; reset_invalid=$resetInvalid; maximum_level=$maximumLevel
            reset_final_invalid=$resetFinalInvalid
            accepted_purchases=$purchases; enemy_kill_notices=$kills; hook_hit_events=$hits
        }
    }
}
$summary | Export-Csv -LiteralPath $OutputPath -NoTypeInformation -Encoding UTF8
if (@($summary).Count -eq 0 -or @($summary | Where-Object complete -ne $true).Count -gt 0) {
    throw "Lifecycle acceptance incomplete: $OutputPath"
}
Write-Output "Lifecycle acceptance passed: $OutputPath"
