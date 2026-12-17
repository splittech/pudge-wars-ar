$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$global:Lab08BuildCalls = 0
$global:Lab08Case = ''

# These fixtures test control flow only. They never run Unity or produce a real APK.
function global:unity {
    if ($args[0] -eq 'test') {
        $position = [Array]::IndexOf($args, '--output')
        $output = $args[$position + 1]
        $result = '<test-run result="Passed" total="1" failed="0" />'
        if ($global:Lab08Case -eq 'failed-report') { $result = '<test-run result="Failed" total="1" failed="1" />' }
        if ($global:Lab08Case -eq 'empty-report') { $result = '<test-run result="Passed" total="0" failed="0" />' }
        if ($global:Lab08Case -ne 'missing-report') { Set-Content -LiteralPath $output -Value $result }
        $global:LASTEXITCODE = 0
        if ($global:Lab08Case -eq 'test-exit') { $global:LASTEXITCODE = 8 }
    } elseif ($args[0] -eq 'build') {
        $global:Lab08BuildCalls++
        Write-Output '[ 940/2082 16s] C_Android_arm64 private-path-sentinel'
        Write-Output '[2082/2082  0s] Done'
        $global:LASTEXITCODE = 0
        if ($global:Lab08Case -eq 'build-exit') { $global:LASTEXITCODE = 6 }
    } else { throw 'Unexpected fake CLI command' }
}

try {
    $redactionDirectory = Join-Path $projectRoot 'Artifacts/laboratory-completion'
    New-Item -ItemType Directory -Force -Path $redactionDirectory | Out-Null
    $redactionPath = Join-Path $redactionDirectory 'redaction-fixture.log'
    $redactionFixture = "-accessToken`r`ntoken-sentinel`r`n-password secret-sentinel`r`n-username=account-sentinel`r`nAuthorization: Bearer bearer-sentinel`r`nPassed 654 tests"
    [IO.File]::WriteAllText($redactionPath, $redactionFixture)
    & (Join-Path $PSScriptRoot 'Protect-UnityLog.ps1') -Path $redactionPath
    $redacted = [IO.File]::ReadAllText($redactionPath)
    if ($redacted -match 'token-sentinel|secret-sentinel|account-sentinel|bearer-sentinel' -or $redacted -notmatch 'Passed 654 tests') {
        throw 'Unity log redaction fixture failed.'
    }
    Write-Output 'PASS log-redaction (fixture; no real credentials)'
    foreach ($caseName in @('test-exit', 'failed-report', 'empty-report', 'missing-report', 'build-exit', 'success')) {
        $global:Lab08Case = $caseName
        $global:Lab08BuildCalls = 0
        $failed = $false
        try {
            $messages = & (Join-Path $PSScriptRoot 'Run-UnityChecks.ps1') -SkipRestore -ArtifactDirectory ('Temp/Lab08Gate/' + $caseName) 6>&1
        } catch { $failed = $true }
        if ($caseName -eq 'success' -and !$failed) {
            $output = $messages -join "`n"
            if ($output -notmatch '940/2082' -or $output -notmatch '2082/2082' -or $output -match 'private-path-sentinel') {
                throw 'Expected only the build counters in the progress output.'
            }
        }
        $expectFailure = $caseName -ne 'success'
        $expectBuilds = 0
        if ($caseName -eq 'build-exit' -or $caseName -eq 'success') { $expectBuilds = 1 }
        if ($failed -ne $expectFailure -or $global:Lab08BuildCalls -ne $expectBuilds) {
            throw "CI guard fixture failed: $caseName, failed=$failed, builds=$global:Lab08BuildCalls"
        }
        Write-Output "PASS $caseName (fixture; build calls=$global:Lab08BuildCalls)"
    }
} finally {
    Remove-Item Function:\unity -ErrorAction SilentlyContinue
}
