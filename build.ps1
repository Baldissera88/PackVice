param([switch]$Msi)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$out = Join-Path $root 'bin'
New-Item -ItemType Directory -Force -Path $out | Out-Null

$refs = 'System.dll', 'System.Core.dll', 'System.Data.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Xml.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll'
$cscArgs = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/langversion:5',
             "/out:$out\PackVice.exe", "/win32icon:$root\PackVice.ico")
$cscArgs += $refs | ForEach-Object { "/r:$_" }
$cscArgs += Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
Write-Output "Built $out\PackVice.exe"

if ($Msi) {
    $candle = Get-Command candle.exe -ErrorAction SilentlyContinue
    $light = Get-Command light.exe -ErrorAction SilentlyContinue
    if (-not $candle -or -not $light) { throw 'WiX Toolset 3 (candle.exe and light.exe) was not found on PATH.' }
    & $candle.Source -nologo -arch x64 -out "$out\PackVice.wixobj" "$root\PackVice.wxs"
    if ($LASTEXITCODE -ne 0) { throw 'candle failed.' }
    & $light.Source -nologo -b $root -out "$out\PackVice.msi" "$out\PackVice.wixobj"
    if ($LASTEXITCODE -ne 0) { throw 'light failed.' }
    Remove-Item "$out\PackVice.wixobj", "$out\PackVice.wixpdb" -ErrorAction SilentlyContinue
    Write-Output "Built $out\PackVice.msi"
}
