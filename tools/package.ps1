# Build a portable Windows x64 archive from explicit inputs.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
& .\build.ps1 -Release
$cargo = "$HOME\.cargo\bin\cargo.exe"
if (!(Test-Path -LiteralPath $cargo)) { $cargo = (Get-Command cargo.exe).Source }
$metadata = & $cargo metadata --locked --offline --format-version=1 --filter-platform x86_64-pc-windows-msvc
if ($LASTEXITCODE -ne 0) { throw 'Cannot read dependency list' }
$packages = (($metadata -join [Environment]::NewLine) | ConvertFrom-Json).packages
$version = ($packages | Where-Object name -eq 'moneywork-core').version
if ($version -notmatch '^\d+\.\d+\.\d+(-preview\.\d+)?$') { throw 'Expected a release or preview version in Cargo.toml' }
$name = "Moneywork-v$version-windows-x64"
$out = Join-Path $root 'dist'
$stage = Join-Path $out ([guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
foreach ($item in @('bin\Moneywork.exe','bin\moneywork-core.exe','examples\Example statement.csv','examples\Example split columns.csv','LICENSE','START HERE.txt')) {
    Copy-Item -LiteralPath (Join-Path $root $item) -Destination $stage
}
# Collect licence text from the crates resolved for the Windows target.
$licenses = @('Moneywork uses the following Rust packages, including build dependencies.',
    'SQLite is bundled through libsqlite3-sys. See https://sqlite.org/copyright.html')
foreach ($p in ($packages | Where-Object { $_.source } | Sort-Object name,version)) {
    $folder = Split-Path -Parent $p.manifest_path
    $files = @(Get-ChildItem -LiteralPath $folder -File | Where-Object Name -Match '^(LICENSE(-MIT|-UNICODE|-BOOST|\.txt)?|NOTICE.*)$')
    if (!$files.Count) { throw "Review the licence for $($p.name)" }
    $licenses += @('',"===== $($p.name) $($p.version)  ($($p.license)) =====")
    foreach ($file in $files) { $licenses += [IO.File]::ReadAllText($file.FullName).Trim() }
}
[IO.File]::WriteAllLines((Join-Path $stage 'Third-party notices.txt'),[string[]]$licenses)
foreach ($file in (Get-ChildItem -LiteralPath $stage -File)) {
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    foreach ($encoding in @([Text.Encoding]::UTF8, [Text.Encoding]::Unicode)) {
        $text = $encoding.GetString($bytes)
        # Only the desktop can contain the optional, fixed Akahu account endpoint.
        if ($file.Name -eq 'Moneywork.exe') {
            $text = $text.Replace('https://api.akahu.io/v1/accounts/', '')
        }
        if ($text -match '(?i)[a-z]:[\\/]Users[\\/]|pinned-household|api\.akahu\.io|(?:app|user)_token_[a-z0-9_-]{8,}|Bearer [a-z0-9_-]{12,}') {
            throw "Review possible machine-specific information in $($file.Name)"
        }
    }
}
$zip = Join-Path $out "$name.zip"
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -Force
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash.ToLowerInvariant()
"$hash  $name.zip" | Set-Content -LiteralPath "$zip.sha256" -Encoding Ascii
$extract = Join-Path $stage 'test extraction'
Expand-Archive -LiteralPath $zip -DestinationPath $extract
& "$PSScriptRoot\test-desktop.ps1" -Folder $extract
Write-Host "$hash  $zip"
