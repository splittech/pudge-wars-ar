param(
    [switch]$SkipRestore,
    [switch]$TestsOnly,
    [string]$ArtifactDirectory = 'Artifacts'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$projectPath = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$artifactPath = Join-Path $projectPath $ArtifactDirectory
New-Item -ItemType Directory -Path $artifactPath -Force | Out-Null
Push-Location $projectPath
try {
    if (-not $SkipRestore) {
        dotnet tool restore
        if ($LASTEXITCODE -ne 0) { throw 'NuGetForUnity CLI restore failed.' }
        $previousRollForward = $env:DOTNET_ROLL_FORWARD
        try {
            $env:DOTNET_ROLL_FORWARD = 'Major'
            dotnet nugetforunity restore .
            if ($LASTEXITCODE -ne 0) { throw 'Unity NuGet package restore failed.' }
        }
        finally {
            $env:DOTNET_ROLL_FORWARD = $previousRollForward
        }
    }

    Write-Host 'Starting Unity import and EditMode tests...'
    $testReport = Join-Path $artifactPath 'editmode.xml'
    Remove-Item -LiteralPath $testReport -Force -ErrorAction SilentlyContinue
    # Windows PowerShell wraps native stderr in ErrorRecord even for normal Unity progress.
    $previousPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        unity test $projectPath --mode EditMode --output $testReport --timeout 1200 -- -nographics 2>&1 |
            ForEach-Object { $_.ToString() } |
            Out-File -LiteralPath (Join-Path $artifactPath 'EditMode.log') -Encoding utf8 -ErrorAction Stop
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }
    if ($LASTEXITCODE -ne 0) { throw 'Unity EditMode tests failed.' }
    if (-not (Test-Path -LiteralPath $testReport)) { throw 'Unity produced no test report.' }
    [xml]$report = Get-Content -LiteralPath $testReport
    $run = $report.'test-run'
    if ($run.result -ne 'Passed' -or [int]$run.total -le 0 -or [int]$run.failed -ne 0) {
        throw 'The NUnit report must contain a nonempty, successful test run.'
    }

    Write-Host "EditMode: $($run.total) tests passed."
    if (-not $TestsOnly) {
        Write-Host 'Starting Android ARM64 build...'
        $lastUpdate = [DateTime]::MinValue
        try {
            $ErrorActionPreference = 'Continue'
            unity build $projectPath --target Android --execute-method Game.Editor.CiBuild.BuildAndroid --output Builds/Android/pudge-wars-ar.apk --log-file (Join-Path $artifactPath 'Android.log') 2>&1 |
                ForEach-Object {
                    # Only publish counters, never raw Editor output.
                    if ($_.ToString() -match '\[\s*(\d+)/(\d+)\s' -and
                        (([DateTime]::UtcNow - $lastUpdate).TotalSeconds -ge 30 -or $Matches[1] -eq $Matches[2])) {
                        Write-Host "Android build tasks: $($Matches[1])/$($Matches[2])"
                        $lastUpdate = [DateTime]::UtcNow
                    }
                }
        }
        finally {
            $ErrorActionPreference = $previousPreference
        }
        if ($LASTEXITCODE -ne 0) { throw 'Unity Android build failed.' }
        Write-Host 'Unity Android build completed.'
    }
}
finally {
    & (Join-Path $PSScriptRoot 'Protect-UnityLog.ps1') -Path @(
        (Join-Path $artifactPath 'EditMode.log'),
        (Join-Path $artifactPath 'Android.log')
    )
    Pop-Location
}
