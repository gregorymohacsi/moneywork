param(
    [string]$Folder = (Join-Path $PSScriptRoot '..\bin'),
    [string[]]$Suite = @('quickstart','protection','colours','card','startup','currency','asb','csv-mapping','classic','investing','register'),
    [string]$Evidence = (Join-Path $env:TEMP ('Moneywork-tests-' + [guid]::NewGuid().ToString('N')))
)
$ErrorActionPreference = 'Stop'
$Folder = (Resolve-Path -LiteralPath $Folder).Path
$exe = Join-Path $Folder 'Moneywork.exe'
foreach ($test in $Suite) {
    if ($test -notmatch '^[a-z0-9-]+$') { throw 'Invalid suite name' }
    $dir = New-Item -ItemType Directory -Path (Join-Path $Evidence $test)
    $report = Join-Path $dir.FullName 'result.txt'
    $arguments = '--smoke "' + $report + '" ignored "' + $dir.FullName + '" ' + $test
    $app = Start-Process -FilePath $exe -WorkingDirectory $Folder -ArgumentList $arguments -PassThru -WindowStyle Hidden
    if (!$app.WaitForExit(180000)) {
        $app.Kill()
        throw "Timed out running $test"
    }
    $result = Get-Content -LiteralPath $report -Raw
    if ($app.ExitCode -ne 0 -or !$result.StartsWith('PASS')) { throw "$test failed. $result" }
    Write-Host "$test $result"
}
Write-Host "Test output in $Evidence"
