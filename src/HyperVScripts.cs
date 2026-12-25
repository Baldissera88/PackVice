namespace PackVice
{
    using System;
    using System.Globalization;
    using System.Text;

    // What host.ps1 is made from. There is no password here: the script opens the protected file itself.
    public sealed class HyperVScriptOptions
    {
        public string Vm, Checkpoint, User;
        public string RunFolder, PackageFolder, PasswordFile;
        public bool Networking = true;
        public bool Revert = true;
        // The script gives up after this long, also when PackVice was closed meanwhile.
        public int MaxMinutes = 180;
    }

    // host.ps1: the PowerShell that runs on this PC and drives the virtual machine over PowerShell Direct.
    public static class HyperVScripts
    {
        public const string HostFile = "host.ps1";
        public const string StopFile = "stop.flag";

        // A PowerShell text in single quotes, where nothing is expanded. PowerShell also ends such a text at the
        // typographic single quotes, so those are doubled too.
        public static string Quote(string s)
        {
            StringBuilder b = new StringBuilder("'");
            foreach (char c in s ?? "")
            {
                if (c == '\r' || c == '\n' || c == '\0') throw new InvalidOperationException("A name or path has a line break in it.");
                b.Append(c);
                if (c == '\'' || (c >= '\u2018' && c <= '\u201B')) b.Append(c);
            }
            return b.Append('\'').ToString();
        }

        public static string Host(HyperVScriptOptions o)
        {
            if (o == null) throw new ArgumentNullException("o");
            StringBuilder b = new StringBuilder();
            b.Append("$ErrorActionPreference = 'Stop'\n");
            b.Append("$vmName = ").Append(Quote(o.Vm)).Append('\n');
            b.Append("$checkpointName = ").Append(Quote(o.Checkpoint)).Append('\n');
            b.Append("$userName = ").Append(Quote(o.User)).Append('\n');
            b.Append("$runFolder = ").Append(Quote(o.RunFolder)).Append('\n');
            b.Append("$packageFolder = ").Append(Quote(o.PackageFolder)).Append('\n');
            b.Append("$passwordFile = ").Append(Quote(o.PasswordFile)).Append('\n');
            b.Append("$entropy = ").Append(Quote(HyperVProtector.EntropyText)).Append('\n');
            b.Append("$networking = ").Append(o.Networking ? "$true" : "$false").Append('\n');
            b.Append("$revert = ").Append(o.Revert ? "$true" : "$false").Append('\n');
            b.Append("$maxMinutes = ").Append(o.MaxMinutes.ToString(CultureInfo.InvariantCulture)).Append('\n');
            b.Append(Body);
            return b.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        const string Body = @"
$tools = Join-Path $runFolder 'Tools'
$results = Join-Path $runFolder 'Results'
$hostFolder = Join-Path $results '_host'
$stage = Join-Path $runFolder 'Stage'
$stopFile = Join-Path $runFolder 'stop.flag'
$stageName = 'vm'
$errorText = $null
$vm = $null
$checkpoint = $null
$session = $null
$adapters = @()
$script:moveFailed = $false
$null = New-Item -ItemType Directory -Force -Path $hostFolder

function Save-Text([string]$Path, [string]$Text) {
    [System.IO.File]::WriteAllText($Path, $Text, (New-Object System.Text.UTF8Encoding($false)))
}

function Write-Status([string]$Text) {
    $status = [ordered]@{ step = $Text; state = 'running'; utc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') }
    Save-Text (Join-Path $results 'status.json') (ConvertTo-Json -InputObject $status)
}

function Save-HostStatus {
    $status = [ordered]@{ ok = ($null -eq $errorText); stage = $stageName; error = $errorText }
    Save-Text (Join-Path $hostFolder 'status.json') (ConvertTo-Json -InputObject $status)
}

function Test-Stop {
    return (Test-Path -LiteralPath $stopFile)
}

# Copies what the test has written in the virtual machine. Everything goes into a staging folder first and is then moved,
# so PackVice does not read half a file. Returns $true when the test in the machine was done before the copy began.
function Copy-Results {
    $script:moveFailed = $false
    $done = Invoke-Command -Session $session -ScriptBlock { Test-Path -LiteralPath 'C:\PackVice\Results\done.flag' }
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
    $null = New-Item -ItemType Directory -Force -Path $stage
    Copy-Item -FromSession $session -Path 'C:\PackVice\Results\*' -Destination $stage -Recurse -Force -ErrorAction SilentlyContinue
    $base = (Get-Item -LiteralPath $stage).FullName
    Get-ChildItem -LiteralPath $stage -Recurse -File -Force | ForEach-Object {
        $relative = $_.FullName.Substring($base.Length + 1)
        if (@('done.flag', 'uninstall-request.json', 'finish-request.json') -contains $relative) { return }
        if ($relative -like '_host*') { return }
        $target = Join-Path $results $relative
        $folder = Split-Path -Parent $target
        if (-not (Test-Path -LiteralPath $folder)) { $null = New-Item -ItemType Directory -Force -Path $folder }
        try { Move-Item -LiteralPath $_.FullName -Destination $target -Force } catch { $script:moveFailed = $true }
    }
    return $done
}

# The buttons of PackVice write a request here; it goes on into the virtual machine.
function Send-Requests {
    foreach ($name in @('uninstall-request.json', 'finish-request.json')) {
        $file = Join-Path $results $name
        if (Test-Path -LiteralPath $file) {
            Copy-Item -ToSession $session -LiteralPath $file -Destination ('C:\PackVice\Results\' + $name + '.tmp') -Force
            Invoke-Command -Session $session -ArgumentList $name -ScriptBlock {
                param($n)
                Move-Item -LiteralPath ('C:\PackVice\Results\' + $n + '.tmp') -Destination ('C:\PackVice\Results\' + $n) -Force
            }
            Remove-Item -LiteralPath $file -Force
        }
    }
}

function Restore-Machine {
    if ((Get-VM -Id $vm.Id).State -ne 'Off') { Stop-VM -VM $vm -TurnOff -Force }
    Restore-VMSnapshot -VMSnapshot $checkpoint -Confirm:$false
}

try {
    if (Test-Stop) { throw 'Stopped.' }
    Write-Status 'Restoring the checkpoint'
    $found = @(Get-VM | Where-Object { $_.Name -eq $vmName })
    if ($found.Count -lt 1) { throw 'The VM was not found.' }
    if ($found.Count -gt 1) { throw 'More than one VM has this name.' }
    $vm = $found[0]
    $points = @(Get-VMSnapshot -VM $vm | Where-Object { $_.Name -eq $checkpointName })
    if ($points.Count -lt 1) { throw 'The checkpoint was not found.' }
    $checkpoint = $points[0]
    Restore-Machine

    if (-not $networking) {
        $adapters = @(Get-VMNetworkAdapter -VM $vm | Where-Object { $_.SwitchName } | ForEach-Object { @{ Adapter = $_; Switch = $_.SwitchName } })
        Get-VMNetworkAdapter -VM $vm | Disconnect-VMNetworkAdapter
    }
    Write-Status 'Starting the virtual machine'
    if ((Get-VM -Id $vm.Id).State -ne 'Running') { Start-VM -VM $vm }

    $stageName = 'connect'
    Write-Status 'Waiting for Windows in the virtual machine'
    Add-Type -AssemblyName System.Security
    $plain = [System.Security.Cryptography.ProtectedData]::Unprotect([System.IO.File]::ReadAllBytes($passwordFile), [System.Text.Encoding]::UTF8.GetBytes($entropy), 'CurrentUser')
    $secure = New-Object System.Security.SecureString
    foreach ($c in [System.Text.Encoding]::UTF8.GetChars($plain)) { $secure.AppendChar($c) }
    [Array]::Clear($plain, 0, $plain.Length)
    $credential = New-Object System.Management.Automation.PSCredential($userName, $secure)
    $until = (Get-Date).AddMinutes(5)
    while ($null -eq $session) {
        if (Test-Stop) { throw 'Stopped.' }
        try {
            $session = New-PSSession -VMId $vm.Id -Credential $credential
        } catch {
            if ((Get-Date) -gt $until) { throw ('No PowerShell session to the virtual machine in 5 minutes. Check the user name and password. ' + $_.Exception.Message) }
            Start-Sleep -Seconds 5
        }
    }

    $stageName = 'copy'
    Write-Status 'Copying the package to the virtual machine'
    Invoke-Command -Session $session -ScriptBlock {
        if (Test-Path -LiteralPath 'C:\PackVice') { Remove-Item -LiteralPath 'C:\PackVice' -Recurse -Force }
        $null = New-Item -ItemType Directory -Force -Path 'C:\PackVice\Tools', 'C:\PackVice\Package', 'C:\PackVice\Results'
    }
    Get-ChildItem -LiteralPath $tools -Force | ForEach-Object { Copy-Item -ToSession $session -LiteralPath $_.FullName -Destination 'C:\PackVice\Tools' -Recurse -Force }
    Get-ChildItem -LiteralPath $packageFolder -Force | ForEach-Object { Copy-Item -ToSession $session -LiteralPath $_.FullName -Destination 'C:\PackVice\Package' -Recurse -Force }

    $stageName = 'run'
    $job = Invoke-Command -Session $session -AsJob -ScriptBlock {
        & (Join-Path $env:windir 'System32\WindowsPowerShell\v1.0\powershell.exe') -NoProfile -ExecutionPolicy Bypass -File 'C:\PackVice\Tools\run.ps1'
    }
    $deadline = (Get-Date).AddMinutes($maxMinutes)
    while (-not (Test-Stop)) {
        $ended = @('Completed', 'Failed', 'Stopped') -contains [string]$job.State
        Send-Requests
        $done = Copy-Results
        if ($done -and -not $script:moveFailed) {
            Save-Text (Join-Path $results 'done.flag') 'done'
            break
        }
        if ($ended -and -not $done) { throw 'The test script in the virtual machine stopped before it was done.' }
        if ((Get-Date) -gt $deadline) { throw 'The test did not finish in time.' }
        Start-Sleep -Seconds 3
    }
} catch {
    $errorText = $_.Exception.Message
} finally {
    Save-HostStatus
    try { if ($null -ne $session) { Remove-PSSession -Session $session } } catch { }
    try {
        if ($null -ne $checkpoint) {
            if ($revert) {
                Restore-Machine
            } else {
                if (Test-Stop) { Stop-VM -VM $vm -TurnOff -Force }
                foreach ($a in $adapters) { Connect-VMNetworkAdapter -VMNetworkAdapter $a.Adapter -SwitchName $a.Switch }
            }
        }
    } catch {
        if ($null -eq $errorText) { $errorText = 'The virtual machine could not be reverted: ' + $_.Exception.Message }
        Save-HostStatus
    }
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}
";
    }
}
