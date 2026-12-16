namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;

    public static class DetectionScriptTests
    {
        const string Code = "{6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D}";

        public static void Run()
        {
            Empty();
            MsiRule();
            RegistryRules();
            FileRules();
            ScriptRule();
            AllRulesMustMatch();
            Operators();
            Quoting();
            Base64();
            HookSetsService();
            CleanFormatting();
        }

        static string One(AppRule r)
        {
            return DetectionScript.ForRules(new AppRule[] { r });
        }

        static void Empty()
        {
            T.Equal("exit 1\r\n", DetectionScript.ForRules(null), "detect: null rules never detect");
            T.Equal("exit 1\r\n", DetectionScript.ForRules(new List<AppRule>()), "detect: no rules never detect");
            AppRule blank = new AppRule();
            blank.Kind = RuleKind.File;
            T.Equal("exit 1\r\n", One(blank), "detect: a rule with nothing to check is skipped");
        }

        static void MsiRule()
        {
            string s = One(AppRule.MsiCode(Code));
            T.Check(s.Contains("function Test-PvMsi"), "msi: the MSI function is there");
            T.Check(s.Contains("Test-PvMsi -ProductCode '" + Code + "' -Operator 'Equal' -Expected ''"), "msi: call with the product code");
            T.Check(s.Contains("function Open-PvKey") && s.Contains("function Test-PvCompare"), "msi: its helpers are there");
            T.Check(!s.Contains("function Test-PvFile") && !s.Contains("function Test-PvScript"), "msi: unused helpers are left out");
            T.Check(s.Contains("Write-Output 'Detected'") && s.Contains("exit 0") && s.TrimEnd().EndsWith("exit 1"), "msi: detected prints and exits 0, otherwise exit 1");
            AppRule v = AppRule.MsiCode(Code);
            v.Op = CompareOp.GreaterThanOrEqual;
            v.Value = "4.2.0";
            T.Check(One(v).Contains("-Operator 'GreaterThanOrEqual' -Expected '4.2.0'"), "msi: version compare");
        }

        static AppRule Reg(RegistryCheck check, CompareOp op, string value)
        {
            AppRule r = new AppRule();
            r.Kind = RuleKind.Registry;
            r.KeyPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Example Software\Example Notes";
            r.ValueName = "Version";
            r.RegistryCheck = check;
            r.Op = op;
            r.Value = value;
            return r;
        }

        static void RegistryRules()
        {
            string key = @"-Path 'HKEY_LOCAL_MACHINE\SOFTWARE\Example Software\Example Notes' -Name 'Version' -Wow $false";
            T.Check(One(Reg(RegistryCheck.Exists, CompareOp.NotConfigured, null)).Contains("Test-PvRegistry " + key + " -Check 'Exists' -Operator 'Equal' -Expected ''"), "registry: exists");
            T.Check(One(Reg(RegistryCheck.DoesNotExist, CompareOp.NotConfigured, null)).Contains("-Check 'DoesNotExist'"), "registry: does not exist");
            T.Check(One(Reg(RegistryCheck.String, CompareOp.Equal, "x")).Contains("-Check 'String' -Operator 'Equal' -Expected 'x'"), "registry: string");
            T.Check(One(Reg(RegistryCheck.Integer, CompareOp.LessThan, "5")).Contains("-Check 'Integer' -Operator 'LessThan' -Expected '5'"), "registry: integer");
            T.Check(One(Reg(RegistryCheck.Version, CompareOp.GreaterThan, "1.2.3")).Contains("-Check 'Version' -Operator 'GreaterThan' -Expected '1.2.3'"), "registry: version");
            AppRule wow = Reg(RegistryCheck.Exists, CompareOp.NotConfigured, null);
            wow.Check32On64 = true;
            T.Check(One(wow).Contains("-Wow $true"), "registry: 32-bit view");
            AppRule key2 = Reg(RegistryCheck.Exists, CompareOp.NotConfigured, null);
            key2.ValueName = null;
            T.Check(One(key2).Contains("-Name ''"), "registry: a key rule has no value name");
            string s = One(Reg(RegistryCheck.Exists, CompareOp.NotConfigured, null));
            T.Check(s.Contains("OpenBaseKey") && s.Contains("Registry32") && s.Contains("Registry64"), "registry: opens both views through OpenBaseKey");
            T.Check(s.Contains("'HKEY_CURRENT_USER' { 'CurrentUser' }") && s.Contains("'HKEY_LOCAL_MACHINE' { 'LocalMachine' }"), "registry: hive names");
        }

        static AppRule File(FileCheck check, CompareOp op, string value)
        {
            AppRule r = new AppRule();
            r.Kind = RuleKind.File;
            r.Path = @"%ProgramFiles%\Example Notes";
            r.FileOrFolder = "notes.exe";
            r.FileCheck = check;
            r.Op = op;
            r.Value = value;
            return r;
        }

        static void FileRules()
        {
            string head = @"Test-PvFile -Path '%ProgramFiles%\Example Notes' -Name 'notes.exe' -Wow $false";
            T.Check(One(File(FileCheck.Exists, CompareOp.NotConfigured, null)).Contains(head + " -Check 'Exists'"), "file: exists");
            T.Check(One(File(FileCheck.DoesNotExist, CompareOp.NotConfigured, null)).Contains("-Check 'DoesNotExist'"), "file: does not exist");
            T.Check(One(File(FileCheck.Version, CompareOp.GreaterThanOrEqual, "4.2.0.0")).Contains("-Check 'Version' -Operator 'GreaterThanOrEqual' -Expected '4.2.0.0'"), "file: version");
            T.Check(One(File(FileCheck.SizeInMB, CompareOp.GreaterThan, "10")).Contains("-Check 'SizeInMB' -Operator 'GreaterThan' -Expected '10'"), "file: size");
            T.Check(One(File(FileCheck.ModifiedDate, CompareOp.LessThan, "2026-12-01T00:00:00")).Contains("-Check 'ModifiedDate' -Operator 'LessThan'"), "file: modified date");
            T.Check(One(File(FileCheck.CreatedDate, CompareOp.NotEqual, "2026-12-01")).Contains("-Check 'CreatedDate' -Operator 'NotEqual'"), "file: created date");
            AppRule wow = File(FileCheck.Exists, CompareOp.NotConfigured, null);
            wow.Check32On64 = true;
            string s = One(wow);
            T.Check(s.Contains("-Wow $true") && s.Contains("%ProgramFiles(x86)%") && s.Contains("SysWOW64"), "file: 32-bit paths are redirected");
            T.Check(s.Contains("ExpandEnvironmentVariables"), "file: environment variables are expanded");
            T.Check(s.Contains("FileVersionRaw") && s.Contains("1MB") && s.Contains("LastWriteTime") && s.Contains("CreationTime"), "file: the properties that are compared");
        }

        static void ScriptRule()
        {
            AppRule r = new AppRule();
            r.Kind = RuleKind.Script;
            r.ScriptText = "if (Test-Path 'C:\\Demo') { Write-Output 'yes' }";
            string s = One(r);
            Match m = Regex.Match(s, "Test-PvScript -Base64 '([^']+)' -Wow \\$false");
            T.Check(m.Success, "script: call with a Base64 script");
            T.Equal(r.ScriptText, m.Success ? DetectionScript.FromBase64(m.Groups[1].Value) : null, "script: the Base64 text decodes to the rule text");
            T.Check(!s.Contains("-EncodedCommand") && s.Contains("-File $file") && s.Contains("WriteAllText($file"), "script: runs it from a temporary file, so the command line limit does not apply");
            T.Check(s.Contains("Remove-Item -LiteralPath $file") && s.Contains("$LASTEXITCODE") && s.Contains("Out-String"), "script: removes the file, checks exit code and output");
            AppRule big = new AppRule();
            big.Kind = RuleKind.Script;
            big.ScriptText = new string('x', 60000);
            string bigScript = One(big);
            T.Check(!bigScript.Contains("-EncodedCommand") && bigScript.Length > 60000, "script: a long script is part of detect.ps1 and not of a command line");
            r.RunAs32Bit = true;
            T.Check(One(r).Contains("-Wow $true") && s.Contains("SysWOW64"), "script: 32-bit option");
            T.Check(!s.Contains("function Test-PvRegistry"), "script: no registry helpers for a script rule");
        }

        static void AllRulesMustMatch()
        {
            List<AppRule> rules = new List<AppRule>();
            rules.Add(AppRule.MsiCode(Code));
            rules.Add(File(FileCheck.Exists, CompareOp.NotConfigured, null));
            rules.Add(Reg(RegistryCheck.Exists, CompareOp.NotConfigured, null));
            string s = DetectionScript.ForRules(rules);
            T.Equal(3, Regex.Matches(s, @"\{ \$detected = \$false \}").Count, "all: one check per rule");
            T.Check(s.IndexOf("$detected = $true", StringComparison.Ordinal) < s.IndexOf("Test-PvMsi -ProductCode", StringComparison.Ordinal), "all: starts as detected");
            T.Check(s.IndexOf("Test-PvMsi -ProductCode", StringComparison.Ordinal) < s.IndexOf("Test-PvFile -Path", StringComparison.Ordinal) && s.IndexOf("Test-PvFile -Path", StringComparison.Ordinal) < s.IndexOf("Test-PvRegistry -Path", StringComparison.Ordinal), "all: rules keep their order");
            T.Check(s.Contains("$ErrorActionPreference = 'Stop'"), "all: errors stop the script, which then does not report Detected");
        }

        static void Operators()
        {
            foreach (CompareOp op in new CompareOp[] { CompareOp.Equal, CompareOp.NotEqual, CompareOp.GreaterThan, CompareOp.GreaterThanOrEqual, CompareOp.LessThan, CompareOp.LessThanOrEqual })
            {
                string s = One(Reg(RegistryCheck.Integer, op, "3"));
                T.Check(s.Contains("-Operator '" + op + "'"), "operator: " + op + " is passed");
                T.Check(s.Contains("'" + op + "' { return"), "operator: " + op + " is handled by the compare function");
            }
            string s2 = DetectionScript.ForRules(new AppRule[] { Reg(RegistryCheck.Integer, CompareOp.Equal, "3") });
            T.Check(s2.Contains("($a -eq $e)") && s2.Contains("($a -ne $e)") && s2.Contains("($a -gt $e)") && s2.Contains("($a -ge $e)") && s2.Contains("($a -lt $e)") && s2.Contains("($a -le $e)"), "operator: PowerShell operators");
            T.Check(s2.Contains("[version]$Actual") && s2.Contains("[int64]$Actual") && s2.Contains("[datetime]$Actual") && s2.Contains("[double]$Actual"), "operator: typed comparisons");
            T.Check(One(Reg(RegistryCheck.String, CompareOp.NotConfigured, "x")).Contains("-Operator 'Equal'"), "operator: not configured means equal");
        }

        static void Quoting()
        {
            T.Equal("'it''s'", DetectionScript.Q("it's"), "quote: single quote is doubled");
            T.Equal("''", DetectionScript.Q(null), "quote: null is empty");
            foreach (char q in new char[] { '\u2018', '\u2019', '\u201A', '\u201B' })
            {
                T.Equal("'a" + q + q + "b'", DetectionScript.Q("a" + q + "b"), "quote: typographic quote U+" + ((int)q).ToString("X4") + " is doubled");
            }
            string hostile = "x\u2019; Remove-Item C:\\ -Recurse; \u2019y";
            AppRule h = Reg(RegistryCheck.String, CompareOp.Equal, hostile);
            h.KeyPath = "HKEY_LOCAL_MACHINE\\SOFTWARE\\Ev\u2019il\u2018";
            h.ValueName = "Na\u201Ame\u201B";
            string hs = One(h);
            T.Check(hs.Contains("-Expected 'x\u2019\u2019; Remove-Item C:\\ -Recurse; \u2019\u2019y'"), "quote: a typographic quote in Expected stays inside its string");
            T.Check(hs.Contains("-Path 'HKEY_LOCAL_MACHINE\\SOFTWARE\\Ev\u2019\u2019il\u2018\u2018'"), "quote: typographic quotes in Path stay inside the string");
            T.Check(hs.Contains("-Name 'Na\u201A\u201Ame\u201B\u201B'"), "quote: typographic quotes in Name stay inside the string");
            AppRule f = File(FileCheck.Exists, CompareOp.NotConfigured, null);
            f.Path = "C:\\Pro\u2019gram";
            f.FileOrFolder = "a\u2018.exe";
            string fs = One(f);
            T.Check(fs.Contains("-Path 'C:\\Pro\u2019\u2019gram'") && fs.Contains("-Name 'a\u2018\u2018.exe'"), "quote: typographic quotes in a file rule stay inside the string");
            AppRule msi = AppRule.MsiCode(Code);
            msi.Value = "1.0\u2019 ; calc";
            T.Check(One(msi).Contains("-Expected '1.0\u2019\u2019 ; calc'"), "quote: typographic quote in an MSI version is doubled");
            AppRule r = Reg(RegistryCheck.String, CompareOp.Equal, "O'Brien; Remove-Item C:\\");
            r.KeyPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Owner's Notes";
            string s = One(r);
            T.Check(s.Contains("-Expected 'O''Brien; Remove-Item C:\\'"), "quote: a value with a quote stays inside its string");
            T.Check(s.Contains("Owner''s Notes"), "quote: a key with a quote stays inside its string");
        }

        static void Base64()
        {
            string text = "Write-Output 'Grüße'\r\nexit 0";
            string enc = DetectionScript.ToBase64(text);
            T.Equal(text, DetectionScript.FromBase64(enc), "base64: UTF-8 round trip");
            T.Equal(text, DetectionScript.DecodeScript(DetectionScript.EncodeScript(text)), "base64: encoded command round trip");
            T.Equal("", DetectionScript.FromBase64(DetectionScript.ToBase64(null)), "base64: null is empty");
            byte[] withBom = new byte[] { 0xEF, 0xBB, 0xBF, 0x61 };
            T.Equal("a", DetectionScript.FromBase64(Convert.ToBase64String(withBom)), "base64: a byte order mark is dropped");
            T.Check(DetectionScript.EncodeScript("a") != DetectionScript.ToBase64("a"), "base64: the two encodings differ");
        }

        static void HookSetsService()
        {
            Func<IList<AppRule>, string> old = Services.DetectionScript;
            try
            {
                Services.DetectionScript = null;
                LocalHooks.Init();
                T.Check(Services.DetectionScript != null, "hook: Init sets Services.DetectionScript");
                string s = Services.DetectionScript(new AppRule[] { AppRule.MsiCode(Code) });
                T.Equal(DetectionScript.ForRules(new AppRule[] { AppRule.MsiCode(Code) }), s, "hook: the service gives the same script");
            }
            finally { Services.DetectionScript = old; }
        }

        static void CleanFormatting()
        {
            List<AppRule> rules = new List<AppRule>();
            rules.Add(AppRule.MsiCode(Code));
            rules.Add(File(FileCheck.Version, CompareOp.Equal, "1.0"));
            rules.Add(Reg(RegistryCheck.Exists, CompareOp.NotConfigured, null));
            AppRule sc = new AppRule();
            sc.Kind = RuleKind.Script;
            sc.ScriptText = "exit 0";
            rules.Add(sc);
            string s = DetectionScript.ForRules(rules);
            T.Check(!Regex.IsMatch(s, "[=\\-#*~_]{4,}"), "clean: no banner lines");
            T.Check(!s.Contains("Write-Host") && !s.Contains("\t"), "clean: no Write-Host, no tabs");
            foreach (char c in s) if (c > 127) { T.Check(false, "clean: only ASCII in the script"); break; }
            T.Check(!s.Contains("#"), "clean: no comments");
        }
    }
}
