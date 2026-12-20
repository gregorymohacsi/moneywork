param([switch]$Release)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$cargo = "$HOME\.cargo\bin\cargo.exe"
$profileName = if ($Release) { 'release' } else { 'dev' }
$outputName = if ($Release) { 'release' } else { 'debug' }
if(!(Test-Path -LiteralPath $cargo)) { $cargo = (Get-Command cargo.exe).Source }
$previousFlags = $env:CARGO_ENCODED_RUSTFLAGS
try {
    if ($Release) {
        # Keep local source and Cargo paths out of the downloadable binary.
        $flags = @('-C','target-feature=+crt-static')
        foreach ($p in @($PSScriptRoot, $env:CARGO_HOME, $HOME)) {
            if ($p) {
                $flags += "--remap-path-prefix=$p=/build"
                $flags += "--remap-path-prefix=$($p.Replace('\','/'))=/build"
            }
        }
        $env:CARGO_ENCODED_RUSTFLAGS = $flags -join [char]31
    }
    & $cargo build --locked --profile $profileName -j 2
} finally {
    $env:CARGO_ENCODED_RUSTFLAGS = $previousFlags
}
if($LASTEXITCODE -ne 0){throw "Rust build failed"}
New-Item -ItemType Directory -Path bin -Force | Out-Null
Copy-Item -LiteralPath "target\$outputName\moneywork-core.exe" -Destination bin\moneywork-core.exe -Force
Copy-Item -LiteralPath "examples\Example statement.csv","examples\Example split columns.csv" -Destination bin -Force
$net = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\UnionMetadata'
$metadata = Get-ChildItem -Path (Join-Path $sdk '10.*\Windows.winmd') | Sort-Object { [version]$_.Directory.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
if (!$metadata) { throw "Windows 10 SDK metadata is required to build local document capture." }
& "$net\csc.exe" /nologo /codepage:65001 /target:winexe /win32icon:desktop\Moneywork.ico /resource:desktop\Appearance.xaml,Moneywork.Appearance.xaml /resource:desktop\CardPayoffHelp.txt,Moneywork.CardPayoffHelp.txt /resource:desktop\ProtectionHelp.txt,Moneywork.ProtectionHelp.txt /platform:x64 /out:bin\Moneywork.exe "/r:$metadata" "/r:$net\System.Runtime.dll" "/r:$net\System.Runtime.WindowsRuntime.dll" "/r:$net\System.Runtime.InteropServices.WindowsRuntime.dll" "/r:$net\WPF\PresentationFramework.dll" "/r:$net\WPF\PresentationCore.dll" "/r:$net\WPF\WindowsBase.dll" "/r:$net\System.Xaml.dll" "/r:$net\System.Windows.Forms.dll" "/r:$net\System.Drawing.dll" "/r:$net\System.Security.dll" "/r:$net\System.Web.Extensions.dll" desktop\*.cs
if($LASTEXITCODE -ne 0){throw "Native UI build failed"}
