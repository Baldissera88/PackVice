<#
.SYNOPSIS
    Builds PackVice on Windows: PackVice.exe, PackVice.com and, with -Msi, PackVice.msi.

.DESCRIPTION
    Uses the C# compiler that ships with .NET Framework 4.x, so no SDK or Visual Studio is needed.
    The MSI needs WiX Toolset 3 (candle.exe and light.exe) on the PATH or in the default install folder.

.PARAMETER Msi
    Also build PackVice.msi with WiX Toolset 3.

.EXAMPLE
    .\build.ps1

.EXAMPLE
    .\build.ps1 -Msi
#>
[CmdletBinding()]
param(
    [switch]$Msi
)

$ErrorActionPreference = 'Stop'
Set-Location -Path $PSScriptRoot

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -Path $csc)) {
    throw 'csc.exe from .NET Framework 4.x was not found.'
}

$refs = 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Data.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'Accessibility.dll', 'System.Management.dll', 'System.Security.dll',
        'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll'
$sources = Get-ChildItem -Path src -Filter *.cs | Sort-Object Name | ForEach-Object { $_.FullName }

# PackVice.exe is the window. PackVice.com is the same sources built for the console. It ships inside the MSI only.
$builds = @(
    @{ Out = 'PackVice.exe'; Extra = @('/target:winexe') },
    @{ Out = 'PackVice.com'; Extra = @('/target:exe', '/define:CONSOLE_BUILD') }
)
foreach ($build in $builds) {
    $cscArgs = @(
        '/nologo', '/platform:anycpu', '/main:PackVice.Program', '/optimize+', '/langversion:5', '/warn:4', '/warnaserror+',
        '/win32icon:PackVice.ico', '/resource:PackVice.ico,PackVice.ico', '/resource:CHANGELOG.md,CHANGELOG.md',
        ('/out:' + $build.Out)
    )
    $cscArgs += $build.Extra
    $cscArgs += $refs | ForEach-Object { "/reference:$_" }
    $cscArgs += $sources

    & $csc @cscArgs
    if ($LASTEXITCODE -ne 0) {
        throw "csc.exe failed with exit code $LASTEXITCODE."
    }
    Write-Output ('Built ' + $build.Out)
}

if ($Msi) {
    $wixBin = $null
    $candle = Get-Command -Name candle.exe -ErrorAction SilentlyContinue
    if ($candle) {
        $wixBin = Split-Path -Path $candle.Source
    }
    else {
        $found = Get-ChildItem -Path "${env:ProgramFiles(x86)}\WiX Toolset v3*\bin\candle.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($found) {
            $wixBin = $found.DirectoryName
        }
    }
    if (-not $wixBin) {
        throw 'WiX Toolset 3 was not found. Install it, or build without -Msi.'
    }
    & (Join-Path $wixBin 'candle.exe') -nologo -arch x64 -out PackVice.wixobj PackVice.wxs
    if ($LASTEXITCODE -ne 0) {
        throw "candle.exe failed with exit code $LASTEXITCODE."
    }
    & (Join-Path $wixBin 'light.exe') -nologo -b $PSScriptRoot -out PackVice.msi PackVice.wixobj
    if ($LASTEXITCODE -ne 0) {
        throw "light.exe failed with exit code $LASTEXITCODE."
    }
    Remove-Item -Path PackVice.wixobj, PackVice.wixpdb -ErrorAction SilentlyContinue
    Write-Output 'Built PackVice.msi'
}
