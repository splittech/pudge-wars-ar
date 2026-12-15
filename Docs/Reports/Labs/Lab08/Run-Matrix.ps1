param(
    [ValidateSet('baseline', 'packing', 'aoi', 'combined', 'all')][string]$Series = 'all',
    [string]$PlayerPath = 'Builds/Laboratory/PudgeLoad.exe',
    [ValidateRange(30, 600)][int]$ClientSeconds = 230
)

$ErrorActionPreference = 'Stop'
$cases = @()
function Case([int]$count, [int]$rate, [string]$packing, [string]$aoi) {
    [pscustomobject]@{ Count=$count; Rate=$rate; Packing=$packing; Aoi=$aoi }
}
if ($Series -eq 'baseline' -or $Series -eq 'all') {
    foreach ($count in @(10,25,50,100)) {
        foreach ($rate in @(10,20,30,60)) { $cases += Case $count $rate 'float' 'all' }
    }
}
if ($Series -eq 'packing' -or $Series -eq 'all') {
    if ($Series -ne 'all') { $cases += Case 100 30 'float' 'all' }
    $cases += Case 100 30 'half' 'all'
}
if ($Series -eq 'aoi' -or $Series -eq 'all') {
    if ($Series -ne 'all') { $cases += Case 100 30 'float' 'all' }
    $cases += Case 100 30 'float' 'distance'
    $cases += Case 100 30 'float' 'grid'
}
if ($Series -eq 'combined' -or $Series -eq 'all') {
    $cases += Case 100 30 'half' 'grid'
}

$data = Join-Path $env:USERPROFILE 'AppData/LocalLow/Splittech/Pudge Wars AR/LoadReports'
$destination = Join-Path $PSScriptRoot 'raw/local-loopback'
New-Item -ItemType Directory -Force -Path $destination | Out-Null
$before = @()
if (Test-Path -LiteralPath $data) { $before = @(Get-ChildItem -LiteralPath $data -Filter '*.csv' | Select-Object -ExpandProperty Name) }
try {
    foreach ($configuration in $cases) {
        $name = "$($configuration.Count)-$($configuration.Rate)-$($configuration.Packing)-$($configuration.Aoi)"
        Write-Output "Lab08 configuration $name"
        & (Join-Path $PSScriptRoot '../Lab05/Run-LocalMatrix.ps1') -PlayerPath $PlayerPath -Modes $configuration.Aoi `
            -TargetCount $configuration.Count -Seed 12345 -SendRate $configuration.Rate -Packing $configuration.Packing `
            -ClientSeconds $ClientSeconds -LogDirectory (Join-Path 'Temp/Lab08Matrix' $name)
    }
} finally {
    if (Test-Path -LiteralPath $data) {
        Get-ChildItem -LiteralPath $data -Filter '*.csv' | Where-Object { $before -notcontains $_.Name } |
            ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $destination }
    }
    foreach ($configuration in $cases) {
        $name = "$($configuration.Count)-$($configuration.Rate)-$($configuration.Packing)-$($configuration.Aoi)"
        $source = Join-Path 'Temp/Lab08Matrix' $name
        if (Test-Path -LiteralPath $source) {
            $logs = Join-Path $PSScriptRoot ("raw/player-logs/" + $name)
            New-Item -ItemType Directory -Force -Path $logs | Out-Null
            Get-ChildItem -LiteralPath $source -File | ForEach-Object {
                Copy-Item -LiteralPath $_.FullName -Destination $logs
            }
        }
    }
}
