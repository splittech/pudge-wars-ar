param(
    [string]$PlayerPath = 'Builds/LaboratoryGameplayAcceptance/PudgeLaboratory.exe',
    [ValidateRange(1024, 65000)][int]$Port = 43777
)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$player = (Resolve-Path -LiteralPath (Join-Path $projectRoot $PlayerPath)).Path
$output = Join-Path $projectRoot ('Artifacts/laboratory-completion/admission/' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmss'))
New-Item -ItemType Directory -Force -Path $output | Out-Null
$actors = New-Object 'System.Collections.Generic.List[object]'
$checks = New-Object 'System.Collections.Generic.List[object]'

function Start-Actor([string]$name, [string]$role, [string]$nickname, [string]$expected, [string]$password, [int]$duration, [string]$leave = 'off') {
    $directory = Join-Path $output $name
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    $arguments = @('-batchmode', '-nographics', '--lab', '--lab-route', 'off',
        '--sessionlab-role', $role, '--sessionlab-scenario', 'admission', '--sessionlab-port', $Port,
        '--sessionlab-nickname', $nickname, '--sessionlab-password', $password,
        '--sessionlab-expected-auth', $expected, '--sessionlab-explicit-leave', $leave,
        '--sessionlab-duration', $duration, '--sessionlab-output', ('"' + $directory + '"'),
        '-logFile', ('"' + (Join-Path $directory 'player.log') + '"'))
    $process = Start-Process -FilePath $player -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $actor = [pscustomobject]@{ Name=$name; Role=$role; Expected=$expected; Directory=$directory; Process=$process; IntentionalKill=$false }
    $actors.Add($actor)
    return $actor
}

function Latest-HostRows {
    $path = Join-Path $output 'host/host-state.csv'
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    $rows = @(Import-Csv -LiteralPath $path)
    if ($rows.Count -eq 0) { return @() }
    $lastTime = $rows[-1].realtime_s
    return @($rows | Where-Object realtime_s -EQ $lastTime)
}

function Wait-State([scriptblock]$predicate, [int]$seconds, [string]$description) {
    $deadline = [DateTime]::UtcNow.AddSeconds($seconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        $rows = @(Latest-HostRows)
        if ($rows.Count -gt 0 -and (& $predicate $rows)) { return $rows }
        Start-Sleep -Milliseconds 250
    }
    throw "Timed out: $description"
}

function Wait-Actor($actor, [int]$seconds = 30) {
    if (-not $actor.Process.WaitForExit($seconds * 1000)) { throw "Actor timeout: $($actor.Name)" }
    if ($actor.Process.ExitCode -ne 0) { throw "Actor failed: $($actor.Name), code=$($actor.Process.ExitCode)" }
    $connectionPath = Join-Path $actor.Directory ($actor.Role + '-connection.csv')
    $rows = @(Import-Csv -LiteralPath $connectionPath)
    if ($rows.Count -eq 0 -or $rows[-1].auth_code -ne $actor.Expected) { throw "Unexpected auth result: $($actor.Name)" }
    $checks.Add([pscustomobject]@{name=$actor.Name; expected=$actor.Expected; observed=$rows[-1].auth_code; passed=$true})
    Write-Output "PASS $($actor.Name): $($rows[-1].auth_code)"
}

try {
    $hostActor = Start-Actor 'host' 'host' 'LabHost' 'Accepted' 'correct' 140
    Wait-State {param($rows) $rows[0].players -eq '1'} 30 'host in Lobby' | Out-Null
    foreach ($case in @(
        @('password', 'PasswordProbe', 'InvalidPassword', 'wrong'),
        @('nickname', 'NicknameProbe', 'InvalidNickname', 'correct'),
        @('protocol', 'ProtocolProbe', 'IncompatibleVersion', 'correct'),
        @('duplicate', 'LabHost', 'NicknameTaken', 'correct')
    )) {
        $probe = Start-Actor $case[0] 'client' $case[1] $case[2] $case[3] 10
        Wait-Actor $probe
    }
    $alice = Start-Actor 'alice' 'client' 'Alice' 'Accepted' 'correct' 100
    $bob = Start-Actor 'bob' 'client' 'Bob' 'Accepted' 'correct' 100
    $carol = Start-Actor 'carol' 'client' 'Carol' 'Accepted' 'correct' 100
    $fullRows = Wait-State {param($rows) $rows[0].players -eq '4'} 30 'four slots occupied'
    $aliceRows = @()
    $aliceDeadline = [DateTime]::UtcNow.AddSeconds(10)
    while ($aliceRows.Count -eq 0 -and [DateTime]::UtcNow -lt $aliceDeadline) {
        $alicePath = Join-Path $alice.Directory 'client-state.csv'
        if (Test-Path -LiteralPath $alicePath) { $aliceRows = @(Import-Csv -LiteralPath $alicePath) }
        if ($aliceRows.Count -eq 0) { Start-Sleep -Milliseconds 100 }
    }
    if ($aliceRows.Count -eq 0) { throw 'Alice state is missing.' }
    $reservedId = $aliceRows[-1].local_id
    $probe = Start-Actor 'fifth' 'client' 'Dave' 'ServerFull' 'correct' 10
    Wait-Actor $probe

    if ($alice.Process.Path -ne $player) { throw 'Unexpected actor path.' }
    $alice.IntentionalKill = $true
    Stop-Process -Id $alice.Process.Id
    $reservedRows = Wait-State {param($rows) @($rows | Where-Object {$_.player_id -eq $reservedId -and $_.roster_connected -eq 'False'}).Count -eq 1} 25 'server detects disconnected Alice'
    $reservedTime = [double]::Parse($reservedRows[-1].network_time, $culture)
    $probe = Start-Actor 'reserved-full' 'client' 'Dave' 'ServerFull' 'correct' 10
    Wait-Actor $probe
    $probe = Start-Actor 'reserved-name' 'client' 'Alice' 'NicknameTaken' 'correct' 10
    Wait-Actor $probe
    $expiredRows = Wait-State {param($rows) $rows[0].players -eq '3' -and @($rows | Where-Object player_id -EQ $reservedId).Count -eq 0} 45 'server reservation expires'
    $expiredTime = [double]::Parse($expiredRows[-1].network_time, $culture)
    if ($expiredTime - $reservedTime -lt 29 -or $expiredTime - $reservedTime -gt 32) { throw 'Unexpected reservation duration.' }

    $replacement = Start-Actor 'replacement' 'client' 'Alice' 'Accepted' 'correct' 12 'on'
    Wait-State {param($rows) $rows[0].players -eq '4'} 15 'nickname and slot reusable after timeout' | Out-Null
    Wait-Actor $replacement 25
    Wait-State {param($rows) $rows[0].players -eq '3'} 5 'explicit leave frees slot immediately' | Out-Null
    Wait-Actor $bob 100
    Wait-Actor $carol 100
    Wait-Actor $hostActor 160
    $hostRows = @(Import-Csv -LiteralPath (Join-Path $hostActor.Directory 'host-state.csv'))
    $maxPlayers = ($hostRows | Measure-Object -Property players -Maximum).Maximum
    if ($maxPlayers -ne 4) { throw 'Unexpected maximum number of player slots.' }
    $checks | Export-Csv -LiteralPath (Join-Path $output 'auth-checks.csv') -NoTypeInformation
    [pscustomobject]@{ passed=$true; reserved_player_id=$reservedId; observed_reservation_seconds=($expiredTime-$reservedTime); max_players=$maxPlayers; explicit_leave_freed_slot=$true } |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'summary.json') -Encoding UTF8
    Write-Output "Admission acceptance passed: $output"
} finally {
    foreach ($actor in $actors) {
        if (-not $actor.Process.HasExited) {
            $current = Get-Process -Id $actor.Process.Id -ErrorAction SilentlyContinue
            if ($current -and $current.Path -eq $player) { Stop-Process -Id $actor.Process.Id }
        }
    }
}
