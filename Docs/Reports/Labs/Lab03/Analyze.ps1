param(
    [Parameter(Mandatory = $true)][string]$InputDirectory,
    [string]$OutputPath = 'lab03-summary.csv'
)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture

function Number([string]$value) {
    $number = 0.0
    if ([double]::TryParse($value, [Globalization.NumberStyles]::Float, $culture, [ref]$number) -and
        -not [double]::IsNaN($number) -and -not [double]::IsInfinity($number)) {
        return $number
    }
    return $null
}

$rows = @()
$inputRows = @()
foreach ($file in Get-ChildItem -LiteralPath $InputDirectory -Filter '*.csv') {
    if ($file.Name.EndsWith('_input.csv')) {
        $inputRows += @(Import-Csv -LiteralPath $file.FullName)
    } else {
        $imported = @(Import-Csv -LiteralPath $file.FullName)
        if ($imported.Count -gt 0 -and $imported[0].scenario -like 'lab03-*') {
            $rows += $imported
        }
    }
}

if ($rows.Count -eq 0) {
    throw 'No Lab03 measurements found. No results were generated.'
}

$summary = foreach ($group in $rows | Group-Object run_id, scenario, role) {
    $samples = @($group.Group)
    $first = $samples[0]
    $complete = $first.role -eq 'client'
    $repeats = @($samples | Group-Object repeat)
    $complete = $complete -and $repeats.Count -ge 3
    foreach ($repeat in $repeats) {
        $duration = ($repeat.Group | ForEach-Object { Number $_.elapsed_s } | Measure-Object -Maximum).Maximum
        $minWarmup = ($repeat.Group | ForEach-Object { Number $_.warmup_s } | Measure-Object -Minimum).Minimum
        if ($duration -lt 60 -or $minWarmup -lt 10) { $complete = $false }
    }
    $configuration = @($samples | Select-Object prediction, configured_rtt_ms, configured_loss_percent,
        input_send_rate, snapshot_send_rate, commit, build_guid -Unique)
    if ($configuration.Count -ne 1) { $complete = $false }

    foreach ($metric in @('rtt_ms', 'error_units', 'corrections_s', 'mirror_bytes_in_s',
        'mirror_bytes_out_s', 'input_packets_hz', 'snapshots_hz', 'input_to_view_ms')) {
        if ($metric -eq 'input_to_view_ms') {
            $values = @($inputRows | Where-Object { $_.run_id -eq $first.run_id } |
                ForEach-Object { Number $_.input_to_view_ms } | Where-Object { $null -ne $_ } | Sort-Object)
        } else {
            $values = @($samples | ForEach-Object { Number $_.$metric } |
                Where-Object { $null -ne $_ } | Sort-Object)
        }
        $mean = 'N/A'
        $p95 = 'N/A'
        if ($values.Count -gt 0) {
            $mean = (($values | Measure-Object -Average).Average).ToString('0.######', $culture)
            $index = [Math]::Max(0, [int][Math]::Ceiling($values.Count * 0.95) - 1)
            $p95 = $values[$index].ToString('0.######', $culture)
        }
        [pscustomobject]@{
            run_id = $first.run_id
            scenario = $first.scenario
            role = $first.role
            complete = $complete
            repeats = $repeats.Count
            metric = $metric
            samples = $values.Count
            mean = $mean
            p95 = $p95
        }
    }
}
$summary | Export-Csv -LiteralPath $OutputPath -NoTypeInformation -Encoding UTF8
Write-Output $OutputPath
