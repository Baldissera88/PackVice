namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    // Registers what this package gives the others. Called once at start-up (StartupHooks).
    public static class LocalHooks
    {
        public static void Init()
        {
            Services.DetectionScript = delegate (IList<AppRule> rules) { return DetectionScript.ForRules(rules); };
        }
    }

    // A PowerShell script that checks detection rules the way Intune does: every rule must match.
    // It writes Detected and exits with 0 when the app is detected, and exits with 1 when not.
    public static class DetectionScript
    {
        const string NL = "\r\n";

        public static string ForRules(IList<AppRule> rules)
        {
            StringBuilder body = new StringBuilder();
            bool compare = false, registry = false, file = false, msi = false, script = false;
            int count = 0;
            if (rules != null)
            {
                foreach (AppRule r in rules)
                {
                    if (r == null) continue;
                    string call = Call(r);
                    if (call == null) continue;
                    count++;
                    body.Append("if (-not (").Append(call).Append(")) { $detected = $false }").Append(NL);
                    switch (r.Kind)
                    {
                        case RuleKind.MsiProductCode: msi = true; registry = true; compare = true; break;
                        case RuleKind.Registry: registry = true; compare = true; break;
                        case RuleKind.File: file = true; compare = true; break;
                        case RuleKind.Script: script = true; break;
                    }
                }
            }
            StringBuilder sb = new StringBuilder();
            if (count == 0)
            {
                sb.Append("exit 1").Append(NL);
                return sb.ToString();
            }
            sb.Append("$ErrorActionPreference = 'Stop'").Append(NL);
            if (compare) sb.Append(NL).Append(CompareFunction);
            if (registry) sb.Append(NL).Append(RegistryFunctions);
            if (msi) sb.Append(NL).Append(MsiFunction);
            if (file) sb.Append(NL).Append(FileFunction);
            if (script) sb.Append(NL).Append(ScriptFunction);
            sb.Append(NL).Append("$detected = $true").Append(NL);
            sb.Append(body.ToString());
            sb.Append("if ($detected) {").Append(NL);
            sb.Append("    Write-Output 'Detected'").Append(NL);
            sb.Append("    exit 0").Append(NL);
            sb.Append("}").Append(NL);
            sb.Append("exit 1").Append(NL);
            return sb.ToString();
        }

        // The call that checks one rule, or null when the rule has nothing to check.
        public static string Call(AppRule r)
        {
            switch (r.Kind)
            {
                case RuleKind.MsiProductCode:
                    if (string.IsNullOrEmpty(r.ProductCode)) return null;
                    return "Test-PvMsi -ProductCode " + Q(r.ProductCode) + " -Operator " + Q(OpName(r.Op)) + " -Expected " + Q(r.Value);
                case RuleKind.Registry:
                    if (string.IsNullOrEmpty(r.KeyPath)) return null;
                    return "Test-PvRegistry -Path " + Q(r.KeyPath) + " -Name " + Q(r.ValueName) + " -Wow " + Bool(r.Check32On64)
                        + " -Check " + Q(r.RegistryCheck.ToString()) + " -Operator " + Q(OpName(r.Op)) + " -Expected " + Q(r.Value);
                case RuleKind.File:
                    if (string.IsNullOrEmpty(r.Path)) return null;
                    return "Test-PvFile -Path " + Q(r.Path) + " -Name " + Q(r.FileOrFolder) + " -Wow " + Bool(r.Check32On64)
                        + " -Check " + Q(r.FileCheck.ToString()) + " -Operator " + Q(OpName(r.Op)) + " -Expected " + Q(r.Value);
                case RuleKind.Script:
                    if (string.IsNullOrEmpty(r.ScriptText)) return null;
                    return "Test-PvScript -Base64 " + Q(ToBase64(r.ScriptText)) + " -Wow " + Bool(r.RunAs32Bit);
            }
            return null;
        }

        static string OpName(CompareOp op)
        {
            return op == CompareOp.NotConfigured ? "Equal" : op.ToString();
        }

        static string Bool(bool b)
        {
            return b ? "$true" : "$false";
        }

        // A single-quoted PowerShell string. PowerShell reads the typographic single quotes like the plain one,
        // so every one of them is doubled. null gives an empty string.
        public static string Q(string s)
        {
            return PsadtScript.Q(s);
        }

        // The script text as the Base64 that powershell.exe -EncodedCommand takes (UTF-16, little endian).
        public static string EncodeScript(string text)
        {
            return Convert.ToBase64String(Encoding.Unicode.GetBytes(text ?? ""));
        }

        public static string DecodeScript(string encoded)
        {
            return Encoding.Unicode.GetString(Convert.FromBase64String(encoded));
        }

        // The script content as Intune stores it for a script rule: UTF-8, Base64.
        public static string ToBase64(string text)
        {
            return Convert.ToBase64String(new UTF8Encoding(false).GetBytes(text ?? ""));
        }

        public static string FromBase64(string b64)
        {
            byte[] b = Convert.FromBase64String(b64);
            string s = new UTF8Encoding(false).GetString(b);
            return s.Length > 0 && s[0] == '﻿' ? s.Substring(1) : s;
        }

        const string CompareFunction =
"function Test-PvCompare {" + NL +
"    param($Actual, [string]$Operator, [string]$Expected, [string]$As)" + NL +
"    try {" + NL +
"        switch ($As) {" + NL +
"            'Version' { $a = [version]$Actual; $e = [version]$Expected }" + NL +
"            'Integer' { $a = [int64]$Actual; $e = [int64]$Expected }" + NL +
"            'Float' { $a = [double]$Actual; $e = [double]$Expected }" + NL +
"            'DateTime' { $a = [datetime]$Actual; $e = [datetime]$Expected }" + NL +
"            default { $a = [string]$Actual; $e = [string]$Expected }" + NL +
"        }" + NL +
"    } catch {" + NL +
"        return $false" + NL +
"    }" + NL +
"    switch ($Operator) {" + NL +
"        'Equal' { return ($a -eq $e) }" + NL +
"        'NotEqual' { return ($a -ne $e) }" + NL +
"        'GreaterThan' { return ($a -gt $e) }" + NL +
"        'GreaterThanOrEqual' { return ($a -ge $e) }" + NL +
"        'LessThan' { return ($a -lt $e) }" + NL +
"        'LessThanOrEqual' { return ($a -le $e) }" + NL +
"    }" + NL +
"    return $false" + NL +
"}" + NL;

        const string RegistryFunctions =
"function Open-PvKey {" + NL +
"    param([string]$Path, [bool]$Wow)" + NL +
"    $i = $Path.IndexOf('\\')" + NL +
"    if ($i -lt 0) { $hiveName = $Path; $sub = '' } else { $hiveName = $Path.Substring(0, $i); $sub = $Path.Substring($i + 1) }" + NL +
"    $hive = switch ($hiveName) {" + NL +
"        'HKEY_LOCAL_MACHINE' { 'LocalMachine' }" + NL +
"        'HKEY_CURRENT_USER' { 'CurrentUser' }" + NL +
"        'HKEY_CLASSES_ROOT' { 'ClassesRoot' }" + NL +
"        'HKEY_USERS' { 'Users' }" + NL +
"        default { throw 'Unknown registry hive' }" + NL +
"    }" + NL +
"    $view = 'Default'" + NL +
"    if ([Environment]::Is64BitOperatingSystem) { if ($Wow) { $view = 'Registry32' } else { $view = 'Registry64' } }" + NL +
"    $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, $view)" + NL +
"    try { return $base.OpenSubKey($sub) } finally { $base.Dispose() }" + NL +
"}" + NL +
NL +
"function Test-PvRegistry {" + NL +
"    param([string]$Path, [string]$Name, [bool]$Wow, [string]$Check, [string]$Operator, [string]$Expected)" + NL +
"    $key = Open-PvKey -Path $Path -Wow $Wow" + NL +
"    try {" + NL +
"        $exists = $null -ne $key" + NL +
"        if ($exists -and $Name) { $exists = $key.GetValueNames() -contains $Name }" + NL +
"        if ($Check -eq 'Exists') { return $exists }" + NL +
"        if ($Check -eq 'DoesNotExist') { return (-not $exists) }" + NL +
"        if (-not $exists) { return $false }" + NL +
"        $value = $key.GetValue($Name)" + NL +
"        $as = switch ($Check) { 'Integer' { 'Integer' } 'Version' { 'Version' } default { 'String' } }" + NL +
"        return (Test-PvCompare -Actual $value -Operator $Operator -Expected $Expected -As $as)" + NL +
"    } finally {" + NL +
"        if ($key) { $key.Dispose() }" + NL +
"    }" + NL +
"}" + NL;

        const string MsiFunction =
"function Test-PvMsi {" + NL +
"    param([string]$ProductCode, [string]$Operator, [string]$Expected)" + NL +
"    $sub = 'SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\' + $ProductCode" + NL +
"    foreach ($hive in 'HKEY_LOCAL_MACHINE', 'HKEY_CURRENT_USER') {" + NL +
"        foreach ($wow in $false, $true) {" + NL +
"            $key = Open-PvKey -Path ($hive + '\\' + $sub) -Wow $wow" + NL +
"            if ($null -eq $key) { continue }" + NL +
"            try {" + NL +
"                if (-not $Expected) { return $true }" + NL +
"                if (Test-PvCompare -Actual $key.GetValue('DisplayVersion') -Operator $Operator -Expected $Expected -As 'Version') { return $true }" + NL +
"            } finally {" + NL +
"                $key.Dispose()" + NL +
"            }" + NL +
"        }" + NL +
"    }" + NL +
"    return $false" + NL +
"}" + NL;

        const string FileFunction =
"function Test-PvFile {" + NL +
"    param([string]$Path, [string]$Name, [bool]$Wow, [string]$Check, [string]$Operator, [string]$Expected)" + NL +
"    $p = $Path" + NL +
"    if ($Wow -and [Environment]::Is64BitOperatingSystem) {" + NL +
"        $p = $p -replace '%ProgramFiles%', '%ProgramFiles(x86)%'" + NL +
"        $p = $p -replace '%CommonProgramFiles%', '%CommonProgramFiles(x86)%'" + NL +
"        $p = $p -replace '%(windir|SystemRoot)%\\\\System32', '%windir%\\SysWOW64'" + NL +
"    }" + NL +
"    $p = [Environment]::ExpandEnvironmentVariables($p)" + NL +
"    if ($Name) { $p = Join-Path $p $Name }" + NL +
"    $exists = Test-Path -LiteralPath $p" + NL +
"    if ($Check -eq 'Exists') { return $exists }" + NL +
"    if ($Check -eq 'DoesNotExist') { return (-not $exists) }" + NL +
"    if (-not $exists) { return $false }" + NL +
"    $item = Get-Item -LiteralPath $p -Force" + NL +
"    switch ($Check) {" + NL +
"        'Version' {" + NL +
"            $v = $item.VersionInfo.FileVersionRaw" + NL +
"            if ($null -eq $v) { $v = $item.VersionInfo.FileVersion }" + NL +
"            return (Test-PvCompare -Actual $v -Operator $Operator -Expected $Expected -As 'Version')" + NL +
"        }" + NL +
"        'SizeInMB' { return (Test-PvCompare -Actual ($item.Length / 1MB) -Operator $Operator -Expected $Expected -As 'Float') }" + NL +
"        'ModifiedDate' { return (Test-PvCompare -Actual $item.LastWriteTime -Operator $Operator -Expected $Expected -As 'DateTime') }" + NL +
"        'CreatedDate' { return (Test-PvCompare -Actual $item.CreationTime -Operator $Operator -Expected $Expected -As 'DateTime') }" + NL +
"    }" + NL +
"    return $false" + NL +
"}" + NL;

        const string ScriptFunction =
"function Test-PvScript {" + NL +
"    param([string]$Base64, [bool]$Wow)" + NL +
"    $dir = 'System32'" + NL +
"    if ($Wow -and [Environment]::Is64BitOperatingSystem) { $dir = 'SysWOW64' }" + NL +
"    elseif (-not [Environment]::Is64BitProcess -and [Environment]::Is64BitOperatingSystem) { $dir = 'Sysnative' }" + NL +
"    $exe = Join-Path $env:windir ($dir + '\\WindowsPowerShell\\v1.0\\powershell.exe')" + NL +
"    $file = Join-Path ([System.IO.Path]::GetTempPath()) ('pv-detect-' + [guid]::NewGuid().ToString('N') + '.ps1')" + NL +
"    try {" + NL +
"        $text = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Base64))" + NL +
"        [System.IO.File]::WriteAllText($file, $text, (New-Object System.Text.UTF8Encoding($true)))" + NL +
"        $out = & $exe -NoProfile -ExecutionPolicy Bypass -File $file" + NL +
"        $code = $LASTEXITCODE" + NL +
"    } finally {" + NL +
"        Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue" + NL +
"    }" + NL +
"    $text = ($out | Out-String).Trim()" + NL +
"    return ($code -eq 0 -and $text.Length -gt 0)" + NL +
"}" + NL;
    }
}
