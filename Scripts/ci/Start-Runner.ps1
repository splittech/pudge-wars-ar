[CmdletBinding()]
param(
    [string]$RunnerDirectory = 'C:\Dev\PudgeRunner',
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repository = 'splittech/pudge-wars-ar'
$api = "https://api.github.com/repos/$repository"
$runnerName = 'pudge-windows-once'
$RunnerDirectory = (Resolve-Path -LiteralPath $RunnerDirectory).Path
foreach ($file in 'config.cmd', 'run.cmd') {
    if (-not (Test-Path -LiteralPath (Join-Path $RunnerDirectory $file) -PathType Leaf)) {
        throw "Missing $file in $RunnerDirectory. See Docs/ci.md."
    }
}
foreach ($tool in 'git.exe', 'git-lfs.exe', 'dotnet.exe', 'unity.exe') {
    Get-Command $tool -CommandType Application -ErrorAction Stop | Out-Null
}
if (Test-Path -LiteralPath (Join-Path $RunnerDirectory '.runner')) {
    throw 'This directory is already registered. Check Settings > Actions > Runners before restarting.'
}

function Register-PudgeRunner {
    $credential = "protocol=https`nhost=github.com`n`n" | git credential fill
    $token = ($credential | Where-Object { $_ -like 'password=*' }) -replace '^password=', ''
    if ($LASTEXITCODE -ne 0 -or !$token) { throw 'Sign in to GitHub with Git Credential Manager.' }
    $headers = @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json' }
    $policy = Invoke-RestMethod "$api/actions/permissions/fork-pr-contributor-approval" -Headers $headers
    if ($policy.approval_policy -ne 'all_external_contributors') {
        throw 'Require approval for all external contributors before using this PC.'
    }
    $queue = Invoke-RestMethod "$api/actions/runs?status=queued" -Headers $headers
    if ($queue.total_count -gt 0) { throw 'Review queued jobs in GitHub Actions before connecting this PC. Start the runner before dispatch.' }
    if ($CheckOnly) {
        Write-Output 'Preflight passed. No runner registered.'
        return
    }

    $registration = Invoke-RestMethod "$api/actions/runners/registration-token" -Method Post -Headers $headers
    if (!$registration.token) { throw 'GitHub did not issue a registration token.' }
    try {
        $env:ACTIONS_RUNNER_INPUT_TOKEN = $registration.token
        & .\config.cmd --unattended --ephemeral --url "https://github.com/$repository" --name $runnerName --work _work
        if ($LASTEXITCODE -ne 0) { throw 'Runner registration failed.' }
    }
    finally {
        Remove-Item Env:ACTIONS_RUNNER_INPUT_TOKEN -ErrorAction SilentlyContinue
    }
}

Push-Location -LiteralPath $RunnerDirectory
try {
    Register-PudgeRunner
    if (!$CheckOnly) {
        $env:PUDGE_CI_ARCHIVE = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../Artifacts/laboratory-completion'))
        Write-Output "Wait for 'Listening for Jobs', then dispatch a trusted branch at https://github.com/$repository/actions/workflows/build.yml"
        & .\run.cmd
        if ($LASTEXITCODE -ne 0) { throw 'Runner exited unexpectedly. Check the local _diag directory.' }
    }
}
finally {
    Pop-Location
}
