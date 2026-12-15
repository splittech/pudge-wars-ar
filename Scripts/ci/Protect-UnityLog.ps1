param(
    [Parameter(Mandatory = $true)][string[]]$Path
)

$ErrorActionPreference = 'Stop'
foreach ($logPath in $Path) {
    if (-not (Test-Path -LiteralPath $logPath)) { continue }
    $resolvedPath = (Resolve-Path -LiteralPath $logPath).Path
    $content = [IO.File]::ReadAllText($resolvedPath)
    $content = [regex]::Replace($content,
        '(?im)^([ \t]*-(?:accessToken|password|username|serial|manualLicenseFile)[ \t]*\r?\n)[^\r\n]*',
        '$1[REDACTED]')
    $content = [regex]::Replace($content,
        '(?im)(-(?:accessToken|password|username|serial|manualLicenseFile)(?:=|[ \t]+))(?:"[^"\r\n]*"|''[^''\r\n]*''|[^ \t\r\n]+)',
        '$1[REDACTED]')
    $content = [regex]::Replace($content,
        '(?im)(Authorization:[ \t]*Bearer[ \t]+)[^ \t\r\n]+',
        '$1[REDACTED]')
    [IO.File]::WriteAllText($resolvedPath, $content, (New-Object Text.UTF8Encoding($false)))
}
