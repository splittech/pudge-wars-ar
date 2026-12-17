param(
    [Parameter(Mandatory)][ValidateSet('Save','Restore')][string]$Mode,
    [Parameter(Mandatory)][ValidatePattern('^[1-9][0-9]{0,18}$')][string]$RunId,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Commit,
    [string]$ArchiveRoot = $env:PUDGE_CI_ARCHIVE,
    [string]$Workspace = $env:GITHUB_WORKSPACE
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$ArchiveRoot -or !$Workspace) { throw 'Missing archive or workspace path. Use Start-Runner.ps1.' }
$archive = Join-Path $ArchiveRoot "run-$RunId"
$reports = Join-Path $Workspace 'Artifacts'
$apk = Join-Path $Workspace 'Builds/Android/pudge-wars-ar.apk'
$files = 'editmode.xml','Android.log','EditMode.log','build-metadata.json','apk.sha256'
$source = $reports
$sourceApk = $apk
if ($Mode -eq 'Restore') {
    $source = $archive
    $sourceApk = Join-Path $archive 'pudge-wars-ar.apk'
}

foreach ($file in $files) {
    $item = Get-Item -LiteralPath (Join-Path $source $file)
    if (!$item.Length -or $item.LinkType) { throw "Invalid report file: $file" }
}
$metadata = Get-Content -Raw -LiteralPath (Join-Path $source 'build-metadata.json') | ConvertFrom-Json
if ($metadata.runId -ne $RunId -or $metadata.commit -ne $Commit -or
    $metadata.runUrl -ne "https://github.com/splittech/pudge-wars-ar/actions/runs/$RunId") {
    throw 'Archive does not match the requested workflow run and commit.'
}
[xml]$xml = Get-Content -Raw -LiteralPath (Join-Path $source 'editmode.xml')
$tests = $xml.'test-run'
if ($tests.result -ne 'Passed' -or [int]$tests.total -le 0 -or [int]$tests.failed -ne 0) {
    throw 'Expected a successful EditMode report.'
}
$hash = (Get-Content -Raw -LiteralPath (Join-Path $source 'apk.sha256')).Trim()
$package = Get-Item -LiteralPath $sourceApk
if (!$package.Length -or $package.LinkType -or $hash -notmatch '^[a-f0-9]{64}$' -or
    (Get-FileHash -LiteralPath $sourceApk -Algorithm SHA256).Hash -ne $hash) {
    throw 'Invalid APK or SHA256 mismatch.'
}

$destination = $archive
$destinationApk = Join-Path $archive 'pudge-wars-ar.apk'
if ($Mode -eq 'Restore') {
    $destination = $reports
    $destinationApk = $apk
}
New-Item -ItemType Directory -Force -Path $destination,(Split-Path $destinationApk) | Out-Null
foreach ($file in $files) {
    Copy-Item -LiteralPath (Join-Path $source $file) -Destination $destination -Force
}
Copy-Item -LiteralPath $sourceApk -Destination $destinationApk -Force
if ((Get-FileHash -LiteralPath $destinationApk).Hash -ne $hash) { throw 'Copy verification failed.' }
Write-Host "$Mode verified: run $RunId, commit $Commit, APK SHA256 $hash"
