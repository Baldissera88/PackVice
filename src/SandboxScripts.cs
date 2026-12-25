namespace PackVice
{
    using System;
    using System.Text;
    using System.Text.RegularExpressions;

    // The PowerShell that runs inside Windows Sandbox. PackVice writes it to the Tools folder of the run.
    public static class SandboxScripts
    {
        static readonly Regex MsiexecWord = new Regex(@"(^|[\s""\\/])msiexec(\.exe)?(\s|$|"")", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex LogSwitch = new Regex(@"(^|\s)[/-]l[*!+ivwaoecmpurx]*(\s|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // An msiexec command without a log switch gets one that writes into the Results folder. Other commands stay as they are.
        public static string PrepareCommand(string command, string logName)
        {
            if (string.IsNullOrEmpty(command)) return command;
            // Two commands in a row: the log switch belongs to the first one, if that is msiexec.
            int amp = command.IndexOf(" & ", StringComparison.Ordinal);
            if (amp > 0) return PrepareCommand(command.Substring(0, amp), logName) + command.Substring(amp);
            if (!MsiexecWord.IsMatch(command) || LogSwitch.IsMatch(command)) return command;
            return command.TrimEnd() + " /l*v " + SandboxPaths.LocalLogs + @"\" + logName;
        }

        // config.json: what step.ps1 and run.ps1 read.
        public static string Config(SandboxOptions o)
        {
            AppPackage p = o.Package;
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Str("install", PrepareCommand(p.InstallCommand, "install-msi.log"));
            w.Str("uninstall", PrepareCommand(p.UninstallCommand, "uninstall-msi.log"));
            w.Bool("asSystem", o.AsSystem);
            w.Bool("bit32", o.Run32Bit);
            w.Num("timeoutMinutes", (long)(o.TimeoutMinutes < 1 ? 1 : o.TimeoutMinutes));
            UninstallMode mode = o.EffectiveUninstall;
            w.Bool("testUninstall", (mode == UninstallMode.Right && !string.IsNullOrEmpty(p.UninstallCommand)) || mode == UninstallMode.Wait);
            w.Str("uninstallMode", UninstallModes.Key(mode));
            w.Num("waitMinutes", (long)SandboxOptions.WaitMinutes);
            w.Bool("discover", o.Discover);
            // Shutting a virtual machine down would take the results with it; PackVice turns it off itself.
            w.Bool("closeWhenDone", o.CloseWhenDone && o.Target != TestEnvKind.HyperV);
            w.End();
            return w.ToString();
        }

        // Tools\detect.ps1: the detection rules of the package, all of which must match.
        public static string Detect(SandboxOptions o)
        {
            if (Services.DetectionScript != null) return Services.DetectionScript(o.Package.Detection);
            return DetectionScript.ForRules(o.Package.Detection);
        }

        static string Lines(string text)
        {
            return text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        // Tools\run.ps1: the logon command.
        public static string Run(SandboxOptions o)
        {
            UninstallMode mode = o.EffectiveUninstall;
            bool uninstall = mode == UninstallMode.Right && o.Package != null && !string.IsNullOrEmpty(o.Package.UninstallCommand);
            StringBuilder sb = new StringBuilder();
            sb.Append(RunHead);
            sb.Append(RunInstall);
            if (!o.Discover) sb.Append(RunDetect);
            sb.Append(RunArp);
            if (uninstall) sb.Append(RunUninstall);
            if (mode == UninstallMode.Wait) sb.Append(RunWait);
            sb.Append(RunTail);
            return Lines(sb.ToString());
        }

        public static string Step(SandboxOptions o)
        {
            return Lines(StepScript);
        }

        const string RunHead = @"$ErrorActionPreference = 'Stop'
$root = 'C:\PackVice'
$results = Join-Path $root 'Results'
$tools = Join-Path $root 'Tools'
$work = Join-Path $root 'Work'
$local = Join-Path $root 'Local'
$localTools = Join-Path $local 'Tools'
$localResults = Join-Path $local 'Results'
$started = Get-Date
$config = Get-Content -LiteralPath (Join-Path $tools 'config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$steps = New-Object System.Collections.ArrayList
$arpNew = @()
$arpLeft = @()
$errorText = $null
$null = New-Item -ItemType Directory -Force -Path (Join-Path $results 'logs')
$null = New-Item -ItemType Directory -Force -Path (Join-Path $localResults 'logs')
$null = New-Item -ItemType Directory -Force -Path $localTools
Copy-Item -Path (Join-Path $tools '*') -Destination $localTools -Recurse -Force

function Get-Now {
    return (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
}

function Save-Json([string]$Path, $Value) {
    $text = ConvertTo-Json -InputObject $Value -Depth 5
    [System.IO.File]::WriteAllText($Path, $text, (New-Object System.Text.UTF8Encoding($false)))
}

function Copy-LocalLogs {
    Get-ChildItem -LiteralPath (Join-Path $localResults 'logs') -File -ErrorAction SilentlyContinue |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $results ('logs\' + $_.Name)) -Force -ErrorAction SilentlyContinue }
}

function Write-Status([string]$Step, [string]$State, [int]$Attempt = 0) {
    $status = [ordered]@{ step = $Step; state = $State; utc = Get-Now }
    if ($Attempt -gt 0) { $status['attempt'] = $Attempt }
    Save-Json (Join-Path $results 'status.json') $status
}

function Save-Steps {
    Copy-LocalLogs
    $logs = @(Get-ChildItem -LiteralPath (Join-Path $results 'logs') -File -ErrorAction SilentlyContinue | ForEach-Object { 'logs\' + $_.Name })
    Save-Json (Join-Path $results 'steps.json') ([ordered]@{ version = 2; mode = [string]$config.uninstallMode; steps = @($steps); arpNew = @($arpNew); arpLeft = @($arpLeft); logs = $logs; error = $errorText })
}

function Add-RequestLog([string]$Text) {
    Add-Content -LiteralPath (Join-Path $results 'logs\requests.log') -Value ((Get-Now) + ' ' + $Text) -ErrorAction SilentlyContinue
}

# A request that PackVice wrote: at most 8 KB of JSON. An uninstall request has a whole number as id that is higher than the
# last one, and a one-line command of at most 4000 characters. Anything else is refused and logged. Returns $null then.
function Read-Request([string]$Path, [long]$LastId, [bool]$NeedCommand) {
    try {
        if ((Get-Item -LiteralPath $Path).Length -gt 8192) { Add-RequestLog 'A request was refused: the file is too large.'; return $null }
        $data = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($null -eq $data) { Add-RequestLog 'A request was refused: it is empty.'; return $null }
        if (-not $NeedCommand) { return [pscustomobject]@{ id = [long]0; command = '' } }
        if ($data.id -isnot [int] -and $data.id -isnot [long]) { Add-RequestLog 'A request was refused: the id is not a number.'; return $null }
        $id = [long]$data.id
        if ($id -le $LastId) { Add-RequestLog 'A request was refused: the id is not higher than the last one.'; return $null }
        $command = [string]$data.command
        if ([string]::IsNullOrWhiteSpace($command) -or $command.Length -gt 4000 -or $command -match '[\x00-\x08\x0A-\x1F]') { Add-RequestLog 'A request was refused: the command is empty, too long or has more than one line.'; return $null }
        return [pscustomobject]@{ id = $id; command = $command }
    } catch {
        Add-RequestLog ('A request was refused: ' + $_.Exception.Message)
        return $null
    }
}

function Get-Text($Key, [string]$Name) {
    $v = $Key.GetValue($Name)
    if ($null -eq $v -or [string]$v -eq '') { return $null }
    return [string]$v
}

function Get-Arp {
    $list = @()
    $targets = @(
        @{ Hive = 'LocalMachine'; View = 'Registry64'; Prefix = 'HKEY_LOCAL_MACHINE'; Root = ''; Is32 = $false },
        @{ Hive = 'LocalMachine'; View = 'Registry32'; Prefix = 'HKEY_LOCAL_MACHINE'; Root = ''; Is32 = $true },
        @{ Hive = 'CurrentUser'; View = 'Registry64'; Prefix = 'HKEY_CURRENT_USER'; Root = ''; Is32 = $false }
    )
    if ($config.asSystem) {
        $targets += @{ Hive = 'Users'; View = 'Registry64'; Prefix = 'HKEY_USERS\S-1-5-18'; Root = 'S-1-5-18\'; Is32 = $false }
        $targets += @{ Hive = 'Users'; View = 'Registry32'; Prefix = 'HKEY_USERS\S-1-5-18'; Root = 'S-1-5-18\'; Is32 = $true }
    }
    foreach ($t in $targets) {
        $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($t.Hive, $t.View)
        $uninstall = $base.OpenSubKey($t.Root + 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall')
        if ($null -ne $uninstall) {
            foreach ($name in $uninstall.GetSubKeyNames()) {
                $k = $uninstall.OpenSubKey($name)
                if ($null -eq $k) { continue }
                if (Get-Text $k 'DisplayName') {
                    $code = $null
                    if ($name -match '^\{[0-9A-Fa-f-]{36}\}$') { $code = $name }
                    $list += [pscustomobject][ordered]@{
                        keyPath = $t.Prefix + '\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\' + $name
                        view32 = $t.Is32
                        displayName = Get-Text $k 'DisplayName'
                        displayVersion = Get-Text $k 'DisplayVersion'
                        publisher = Get-Text $k 'Publisher'
                        uninstallString = Get-Text $k 'UninstallString'
                        quietUninstallString = Get-Text $k 'QuietUninstallString'
                        productCode = $code
                    }
                }
                $k.Dispose()
            }
            $uninstall.Dispose()
        }
        $base.Dispose()
    }
    return $list
}

function Invoke-Step([string]$Name, [int]$Attempt = 0) {
    $suffix = ''
    if ($Attempt -gt 0) { $suffix = '-' + $Attempt }
    Write-Status $Name 'running' $Attempt
    $localFile = Join-Path $localResults ($Name + $suffix + '.json')
    $resultFile = Join-Path $results ($Name + $suffix + '.json')
    Remove-Item -LiteralPath $localFile, $resultFile -ErrorAction SilentlyContinue
    $script = Join-Path $localTools 'step.ps1'
    $startError = $null
    if ($config.asSystem) {
        $taskName = 'PackVice-' + $Name + $suffix
        $action = New-ScheduledTaskAction -Execute (Join-Path $env:windir 'System32\WindowsPowerShell\v1.0\powershell.exe') -Argument ('-NoProfile -ExecutionPolicy Bypass -File ""' + $script + '"" -Step ' + $Name + ' -Attempt ' + $Attempt)
        $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)
        $null = Register-ScheduledTask -TaskName $taskName -Action $action -Principal $principal -Settings $settings -Force
        Start-ScheduledTask -TaskName $taskName
        $until = (Get-Date).AddSeconds(15)
        do {
            Start-Sleep -Seconds 1
            $info = Get-ScheduledTaskInfo -TaskName $taskName
        } while ($info.LastTaskResult -eq 267011 -and -not (Test-Path -LiteralPath $localFile) -and (Get-Date) -lt $until)
        if (-not (Test-Path -LiteralPath $localFile) -and $info.LastTaskResult -eq 267011) {
            $startError = 'The scheduled task for the SYSTEM account did not start (result 0x' + ([uint32]$info.LastTaskResult).ToString('X') + ').'
        }
        $deadline = (Get-Date).AddMinutes([int]$config.timeoutMinutes + 2)
        while ($null -eq $startError -and -not (Test-Path -LiteralPath $localFile) -and (Get-Date) -lt $deadline) {
            Start-Sleep -Seconds 2
            $state = (Get-ScheduledTask -TaskName $taskName).State
            if ([string]$state -ne 'Running' -and -not (Test-Path -LiteralPath $localFile)) {
                Start-Sleep -Seconds 2
                if (-not (Test-Path -LiteralPath $localFile)) {
                    $info = Get-ScheduledTaskInfo -TaskName $taskName
                    $startError = 'The step stopped without a result (task result 0x' + ([uint32]$info.LastTaskResult).ToString('X') + '). See logs\step-' + $Name + $suffix + '.log.'
                }
            }
        }
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    } else {
        & (Join-Path $env:windir 'System32\WindowsPowerShell\v1.0\powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $script -Step $Name -Attempt $Attempt
    }
    Copy-LocalLogs
    if (Test-Path -LiteralPath $localFile) {
        Copy-Item -LiteralPath $localFile -Destination $resultFile -Force
        return Get-Content -LiteralPath $localFile -Raw -Encoding UTF8 | ConvertFrom-Json
    }
    if ($startError) {
        return [pscustomobject]@{ name = $Name; exitCode = -1; timedOut = $false; detected = $false; output = ''; error = $startError }
    }
    return [pscustomobject]@{ name = $Name; exitCode = -1; timedOut = $true; detected = $false; output = '' }
}

try {
    Write-Status 'copy' 'running'
    $null = New-Item -ItemType Directory -Force -Path $work
    Copy-Item -Path (Join-Path $root 'Package\*') -Destination $work -Recurse -Force
    Write-Status 'arp-before' 'running'
    $before = @(Get-Arp)
    Save-Json (Join-Path $results 'arp-before.json') $before
";

        const string RunInstall = @"    $r = Invoke-Step 'install'
    $null = $steps.Add($r)
";

        const string RunDetect = @"    $r = Invoke-Step 'detect-install'
    $null = $steps.Add($r)
";

        const string RunArp = @"    Write-Status 'arp-after' 'running'
    $after = @(Get-Arp)
    Save-Json (Join-Path $results 'arp-after.json') $after
    $known = @{}
    foreach ($b in $before) { $known[$b.keyPath + '|' + $b.view32] = $true }
    $arpNew = @($after | Where-Object { -not $known.ContainsKey($_.keyPath + '|' + $_.view32) })
";

        const string RunUninstall = @"    $r = Invoke-Step 'uninstall'
    $null = $steps.Add($r)
    $r = Invoke-Step 'detect-uninstall'
    $null = $steps.Add($r)
    Write-Status 'arp-after-uninstall' 'running'
    $afterUninstall = @(Get-Arp)
    Save-Json (Join-Path $results 'arp-after-uninstall.json') $afterUninstall
    $stay = @{}
    foreach ($a in $afterUninstall) { $stay[$a.keyPath + '|' + $a.view32] = $true }
    $arpLeft = @($arpNew | Where-Object { $stay.ContainsKey($_.keyPath + '|' + $_.view32) })
";

        const string RunWait = @"    Save-Steps
    $attempt = 0
    $lastId = [long]0
    $finished = $false
    $waitLimit = [int]$config.waitMinutes
    $waitUntil = (Get-Date).AddMinutes($waitLimit)
    $beat = Get-Date
    Write-Status 'waiting-uninstall' 'waiting'
    while (-not $finished -and (Get-Date) -lt $waitUntil) {
        $finishFile = Join-Path $results 'finish-request.json'
        $requestFile = Join-Path $results 'uninstall-request.json'
        if (Test-Path -LiteralPath $finishFile) {
            $request = Read-Request $finishFile 0 $false
            Remove-Item -LiteralPath $finishFile -Force -ErrorAction SilentlyContinue
            if ($null -ne $request) { $finished = $true }
        } elseif (Test-Path -LiteralPath $requestFile) {
            $request = Read-Request $requestFile $lastId $true
            Remove-Item -LiteralPath $requestFile -Force -ErrorAction SilentlyContinue
            if ($null -ne $request) {
                $lastId = $request.id
                $attempt++
                Save-Json (Join-Path $localTools ('request-' + $attempt + '.json')) ([ordered]@{ id = $request.id; command = $request.command })
                $r = Invoke-Step 'uninstall' $attempt
                $null = $steps.Add($r)
                $r = Invoke-Step 'detect-uninstall' $attempt
                $null = $steps.Add($r)
                Write-Status 'arp-after-uninstall' 'running' $attempt
                $afterUninstall = @(Get-Arp)
                Save-Json (Join-Path $results ('arp-after-uninstall-' + $attempt + '.json')) $afterUninstall
                $stay = @{}
                foreach ($a in $afterUninstall) { $stay[$a.keyPath + '|' + $a.view32] = $true }
                $arpLeft = @($arpNew | Where-Object { $stay.ContainsKey($_.keyPath + '|' + $_.view32) })
                Save-Steps
                Write-Status 'waiting-uninstall' 'waiting' $attempt
                $waitUntil = (Get-Date).AddMinutes($waitLimit)
                $beat = Get-Date
            }
        } else {
            Start-Sleep -Seconds 2
            if (((Get-Date) - $beat).TotalSeconds -ge 10) {
                Write-Status 'waiting-uninstall' 'waiting' $attempt
                $beat = Get-Date
            }
        }
    }
    if (-not $finished) { $errorText = 'No answer came in ' + $waitLimit + ' minutes, so the test ended by itself.' }
";

        const string RunTail = @"    Write-Status 'logs' 'running'
    $sources = @(
        @{ Folder = 'C:\Windows\Temp'; Tag = 'windows-temp' },
        @{ Folder = 'C:\ProgramData'; Tag = 'programdata' },
        @{ Folder = $env:TEMP; Tag = 'user-temp' }
    )
    foreach ($s in $sources) {
        Get-ChildItem -LiteralPath $s.Folder -Filter '*.log' -File -ErrorAction SilentlyContinue |
            Where-Object { $_.LastWriteTime -ge $started -and $_.Length -lt 50MB } |
            ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $results ('logs\' + $s.Tag + '-' + $_.Name)) -Force -ErrorAction SilentlyContinue }
    }
} catch {
    $errorText = $_.Exception.Message
} finally {
    Save-Steps
    Set-Content -LiteralPath (Join-Path $results 'done.flag') -Value 'done'
    Write-Status 'done' 'done'
    if ($config.closeWhenDone) {
        Start-Sleep -Seconds 3
        & shutdown.exe /s /t 5 /f
    }
}
";

        const string StepScript = @"param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('install', 'uninstall', 'detect-install', 'detect-uninstall')]
    [string]$Step,
    [int]$Attempt = 0
)

$ErrorActionPreference = 'Stop'
$root = 'C:\PackVice'
$results = Join-Path $root 'Local\Results'
$tools = Join-Path $root 'Local\Tools'
$work = Join-Path $root 'Work'
$null = New-Item -ItemType Directory -Force -Path (Join-Path $results 'logs')
$suffix = ''
if ($Attempt -gt 0) { $suffix = '-' + $Attempt }
Start-Transcript -LiteralPath (Join-Path $results ('logs\step-' + $Step + $suffix + '.log')) -Force | Out-Null
$config = Get-Content -LiteralPath (Join-Path $tools 'config.json') -Raw -Encoding UTF8 | ConvertFrom-Json

function Get-Now {
    return (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
}

function Save-Json([string]$Path, $Value) {
    $text = ConvertTo-Json -InputObject $Value -Depth 5
    [System.IO.File]::WriteAllText($Path, $text, (New-Object System.Text.UTF8Encoding($false)))
}

$started = Get-Now
if ($Step -eq 'install' -or $Step -eq 'uninstall') {
    if ($Step -eq 'install') { $command = $config.install }
    elseif ($Attempt -gt 0) { $command = [string](Get-Content -LiteralPath (Join-Path $tools ('request-' + $Attempt + '.json')) -Raw -Encoding UTF8 | ConvertFrom-Json).command }
    else { $command = $config.uninstall }
    $cmd = Join-Path $env:windir 'System32\cmd.exe'
    if ($config.bit32 -and [Environment]::Is64BitOperatingSystem) { $cmd = Join-Path $env:windir 'SysWOW64\cmd.exe' }
    $exitCode = -1
    $timedOut = $false
    $problem = $null
    try {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $cmd
        $psi.Arguments = '/S /C ""' + $command + '""'
        $psi.WorkingDirectory = $work
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $p = [System.Diagnostics.Process]::Start($psi)
        $null = $p.Handle
        if ($p.WaitForExit([int]$config.timeoutMinutes * 60000)) {
            $p.WaitForExit()
            $exitCode = $p.ExitCode
        } else {
            $timedOut = $true
            & taskkill.exe /PID $p.Id /T /F | Out-Null
        }
    } catch {
        $problem = $_.Exception.Message
    }
    Save-Json (Join-Path $results ($Step + $suffix + '.json')) ([ordered]@{
        name = $Step
        attempt = $Attempt
        command = $command
        exitCode = $exitCode
        startedUtc = $started
        endedUtc = Get-Now
        timedOut = $timedOut
        asSystem = [bool]$config.asSystem
        bit32 = [bool]($config.bit32 -and [Environment]::Is64BitOperatingSystem)
        error = $problem
    })
} else {
    $output = & (Join-Path $env:windir 'System32\WindowsPowerShell\v1.0\powershell.exe') -NoProfile -ExecutionPolicy Bypass -File (Join-Path $tools 'detect.ps1')
    $exitCode = $LASTEXITCODE
    $text = ($output | Out-String).Trim()
    Save-Json (Join-Path $results ($Step + $suffix + '.json')) ([ordered]@{
        name = $Step
        attempt = $Attempt
        detected = ($exitCode -eq 0 -and $text.Length -gt 0)
        output = $text
        exitCode = $exitCode
    })
}
Stop-Transcript | Out-Null
";
    }
}
