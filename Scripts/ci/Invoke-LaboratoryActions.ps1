param(
    [ValidateSet('Status', 'Dispatch', 'Download')][string]$Action = 'Status',
    [string]$Branch = 'codex/laboratory-completion-20261215',
    [long]$RunId = 0,
    [string]$OutputDirectory = 'Artifacts/laboratory-completion/github'
)

$ErrorActionPreference = 'Stop'
$repository = 'splittech/pudge-wars-ar'
$api = 'https://api.github.com/repos/' + $repository
$credentialLines = "protocol=https`nhost=github.com`n`n" | git credential fill
$credentials = @{}
foreach ($line in $credentialLines) {
    $parts = $line -split '=', 2
    if ($parts.Count -eq 2) { $credentials[$parts[0]] = $parts[1] }
}
if (-not $credentials.password) { throw 'No GitHub credential is available.' }
$headers = @{
    Authorization = 'Bearer ' + $credentials.password
    Accept = 'application/vnd.github+json'
    'X-GitHub-Api-Version' = '2022-11-28'
}
try {
    New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
    if ($Action -eq 'Dispatch') {
        $dispatch = @{ ref = $Branch }
        if ($RunId -gt 0) {
            $dispatch.inputs = @{ republish_run = "$RunId" }
        }
        $body = $dispatch | ConvertTo-Json
        Invoke-RestMethod -Method Post -Headers $headers -Uri ($api + '/actions/workflows/build.yml/dispatches') -Body $body -ContentType 'application/json' | Out-Null
        Write-Output "Dispatched build.yml on $Branch"
    } elseif ($Action -eq 'Download') {
        if ($RunId -le 0) { throw 'RunId is required for downloading artifacts.' }
        $artifacts = Invoke-RestMethod -Headers $headers -Uri ($api + '/actions/runs/' + $RunId + '/artifacts')
        foreach ($artifact in $artifacts.artifacts) {
            if ($artifact.expired) { continue }
            $output = Join-Path $OutputDirectory ($artifact.name + '.zip')
            Invoke-WebRequest -Headers $headers -Uri $artifact.archive_download_url -OutFile $output -UseBasicParsing
            Write-Output $output
        }
    } else {
        $runs = Invoke-RestMethod -Headers $headers -Uri ($api + '/actions/runs?per_page=10&branch=' + [Uri]::EscapeDataString($Branch))
        $summary = @($runs.workflow_runs | Select-Object id,head_sha,head_branch,status,conclusion,html_url,created_at)
        $summary | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'runs.json') -Encoding UTF8
        $summary | ConvertTo-Json -Depth 4
        if ($RunId -gt 0) {
            $jobs = Invoke-RestMethod -Headers $headers -Uri ($api + '/actions/runs/' + $RunId + '/jobs')
            $jobSummary = @($jobs.jobs | Select-Object name,status,conclusion,@{n='steps';e={@($_.steps | Select-Object name,status,conclusion)}})
            $jobSummary | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory ('jobs-' + $RunId + '.json')) -Encoding UTF8
            $jobSummary | ConvertTo-Json -Depth 6
        }
    }
} finally {
    $headers.Clear()
    $credentials.Clear()
    $credentialLines = $null
}
