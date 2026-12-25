namespace PackVice
{
    using System;

    // The PowerShell that runs in the test machine for a capture. It uses the same folders as a test (C:\PackVice\Package,
    // Tools, Results) and the same status.json, finish-request.json and done.flag.
    public static class CaptureScripts
    {
        // The step names of status.json.
        public const string StepCopy = "capture-copy", StepBefore = "capture-before", StepSetup = "capture-setup",
            StepWaiting = "waiting-done", StepAfter = "capture-after", StepDiff = "capture-diff";
        public const string ErrorFile = "capture-error.txt";
        public const int WaitMinutes = 120;

        public static string StepText(string step)
        {
            switch (step)
            {
                case StepCopy: return "Copying the setup file";
                case StepBefore: return "Reading the files and registry before the setup";
                case StepSetup: return "Running the setup";
                case StepWaiting: return "Waiting for you to finish the setup";
                case StepAfter: return "Reading the files and registry again";
                case StepDiff: return "Collecting what the setup changed";
                case "done": return "Done";
            }
            return step ?? "";
        }

        public static string Config(string setupFile, string arguments, bool silent)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Str("setup", setupFile);
            w.Str("arguments", arguments ?? "");
            w.Bool("silent", silent);
            w.Num("waitMinutes", (long)WaitMinutes);
            w.End();
            return w.ToString();
        }

        public static string Run()
        {
            return Script.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        const string Script = @"$ErrorActionPreference = 'Stop'
$root = 'C:\PackVice'
$results = Join-Path $root 'Results'
$tools = Join-Path $root 'Tools'
$work = Join-Path $root 'Work'
$local = Join-Path $root 'Local'
$capture = Join-Path $results 'capture'
$config = Get-Content -LiteralPath (Join-Path $tools 'config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Write-Status([string]$Step, [string]$State) {
    $status = [ordered]@{ step = $Step; state = $State; utc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') }
    [System.IO.File]::WriteAllText((Join-Path $results 'status.json'), (ConvertTo-Json -InputObject $status), $utf8)
}

function Invoke-Snapshot([string[]]$Arguments) {
    $p = Start-Process -FilePath (Join-Path $local 'PackVice.exe') -ArgumentList $Arguments -Wait -PassThru -WindowStyle Hidden
    if ($p.ExitCode -ne 0) { throw ('PackVice capture-snapshot ended with exit code ' + $p.ExitCode + '.') }
}

# The setup file and its arguments as a program to start.
function Get-SetupCommand {
    $file = Join-Path $work $config.setup
    $rest = [string]$config.arguments
    switch ([System.IO.Path]::GetExtension($file).ToLowerInvariant()) {
        '.msi' {
            if ($config.silent -and -not $rest) { $rest = '/qn /norestart' }
            return @{ Program = (Join-Path $env:windir 'System32\msiexec.exe'); Arguments = ('/i ""' + $file + '"" ' + $rest) }
        }
        '.ps1' { return @{ Program = (Join-Path $env:windir 'System32\WindowsPowerShell\v1.0\powershell.exe'); Arguments = ('-NoProfile -ExecutionPolicy Bypass -File ""' + $file + '"" ' + $rest) } }
        { $_ -eq '.bat' -or $_ -eq '.cmd' } { return @{ Program = (Join-Path $env:windir 'System32\cmd.exe'); Arguments = ('/S /C """"' + $file + '"" ' + $rest + '""') } }
        '.vbs' { return @{ Program = (Join-Path $env:windir 'System32\wscript.exe'); Arguments = ('""' + $file + '"" ' + $rest) } }
        default { return @{ Program = $file; Arguments = $rest } }
    }
}

# A process in session 0 has no window anyone can see (PowerShell Direct into a virtual machine), so the setup is started
# for the signed-in user by a scheduled task.
function Start-Setup {
    $c = Get-SetupCommand
    if ((Get-Process -Id $PID).SessionId -ne 0) {
        $start = @{ FilePath = $c.Program; WorkingDirectory = $work; PassThru = $true }
        if ($c.Arguments.Trim()) { $start['ArgumentList'] = $c.Arguments.Trim() }
        return Start-Process @start
    }
    $user = (Get-CimInstance Win32_ComputerSystem).UserName
    if (-not $user) {
        if (-not $config.silent) { throw 'Nobody is signed in to the virtual machine. Take the checkpoint while a user is signed in, or run the setup silently.' }
        $start = @{ FilePath = $c.Program; WorkingDirectory = $work; PassThru = $true }
        if ($c.Arguments.Trim()) { $start['ArgumentList'] = $c.Arguments.Trim() }
        return Start-Process @start
    }
    $action = @{ Execute = $c.Program; WorkingDirectory = $work }
    if ($c.Arguments.Trim()) { $action['Argument'] = $c.Arguments.Trim() }
    $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)
    $null = Register-ScheduledTask -TaskName 'PackVice-capture' -Action (New-ScheduledTaskAction @action) -Principal $principal -Settings $settings -Force
    Start-ScheduledTask -TaskName 'PackVice-capture'
    Start-Sleep -Seconds 5
    return $null
}

function Test-Running($Process) {
    if ($null -eq $Process) { return ([string](Get-ScheduledTask -TaskName 'PackVice-capture').State -eq 'Running') }
    if (-not $Process.HasExited) { return $true }
    # A setup often starts another program and ends.
    return [bool](Get-CimInstance Win32_Process -Filter ('ParentProcessId=' + $Process.Id))
}

function Save-Shortcuts {
    $list = Join-Path $capture 'shortcut-paths.txt'
    if (-not (Test-Path -LiteralPath $list)) { return }
    $shell = New-Object -ComObject WScript.Shell
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $found = @()
    foreach ($path in [System.IO.File]::ReadAllLines($list, $utf8)) {
        if (-not $path) { continue }
        try {
            $link = $shell.CreateShortcut($path)
            $target = $link.TargetPath
            # A shortcut of Windows Installer does not name its program: ask Windows Installer.
            try {
                $record = $installer.GetType().InvokeMember('ShortcutTarget', 'GetProperty', $null, $installer, @($path))
                $product = $record.GetType().InvokeMember('StringData', 'GetProperty', $null, $record, @(1))
                $component = $record.GetType().InvokeMember('StringData', 'GetProperty', $null, $record, @(3))
                if ($product -and $component) {
                    $real = $installer.GetType().InvokeMember('ComponentPath', 'GetProperty', $null, $installer, @($product, $component))
                    if ($real) { $target = $real }
                }
            } catch { }
            $found += [pscustomobject][ordered]@{ path = $path; target = $target; arguments = $link.Arguments; workingDirectory = $link.WorkingDirectory; description = $link.Description; iconLocation = $link.IconLocation }
        } catch { }
    }
    [System.IO.File]::WriteAllText((Join-Path $capture 'shortcuts.json'), (ConvertTo-Json -InputObject @($found) -Depth 3), $utf8)
}

try {
    Write-Status 'capture-copy' 'running'
    $null = New-Item -ItemType Directory -Force -Path $work, $local, $capture
    Copy-Item -LiteralPath (Join-Path $tools 'PackVice.exe') -Destination $local -Force
    Copy-Item -Path (Join-Path $root 'Package\*') -Destination $work -Recurse -Force
    Write-Status 'capture-before' 'running'
    $beforeFile = Join-Path $local 'before.pvsnap'
    $afterFile = Join-Path $local 'after.pvsnap'
    Invoke-Snapshot @('capture-snapshot', '--out', $beforeFile)

    Write-Status 'capture-setup' 'running'
    $finishFile = Join-Path $results 'finish-request.json'
    $process = Start-Setup
    $until = (Get-Date).AddMinutes([int]$config.waitMinutes)
    $beat = (Get-Date).AddSeconds(-60)
    $finished = $false
    while (-not $finished) {
        if (Test-Path -LiteralPath $finishFile) { $finished = $true }
        elseif ($config.silent -and -not (Test-Running $process)) {
            # Time for services and first starts to settle.
            Start-Sleep -Seconds 20
            $finished = $true
        }
        elseif ((Get-Date) -gt $until) { throw ('The setup was not finished in ' + $config.waitMinutes + ' minutes.') }
        else {
            if (((Get-Date) - $beat).TotalSeconds -ge 10) {
                if ($config.silent) { Write-Status 'capture-setup' 'running' } else { Write-Status 'waiting-done' 'waiting' }
                $beat = Get-Date
            }
            Start-Sleep -Seconds 2
        }
    }
    Remove-Item -LiteralPath $finishFile -Force -ErrorAction SilentlyContinue

    Write-Status 'capture-after' 'running'
    Invoke-Snapshot @('capture-snapshot', '--out', $afterFile)
    Write-Status 'capture-diff' 'running'
    Invoke-Snapshot @('capture-snapshot', '--diff', $beforeFile, $afterFile, '--out', $capture)
    Save-Shortcuts
} catch {
    [System.IO.File]::WriteAllText((Join-Path $results 'capture-error.txt'), $_.Exception.Message, $utf8)
} finally {
    Set-Content -LiteralPath (Join-Path $results 'done.flag') -Value 'done'
    Write-Status 'done' 'done'
}
";
    }
}
