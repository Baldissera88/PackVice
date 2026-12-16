namespace PackVice.Tests
{
    using System;

    public static class UninstallGuessTests
    {
        const string Code = "{6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D}";

        public static void Run()
        {
            Msi();
            Quiet();
            Inno();
            Nsis();
            Burn();
            Chromium();
            Squirrel();
            InstallShield();
            Unknown();
            Splitting();
            FromApp();
        }

        static string Guess(string uninstall, string quiet, string code)
        {
            string note;
            return UninstallGuess.FromStrings(uninstall, quiet, code, out note);
        }

        static void Chromium()
        {
            string chrome = "\"C:\\Program Files\\Google\\Chrome\\Application\\120.0.6099.109\\Installer\\setup.exe\" --uninstall --channel=stable --system-level --verbose-logging";
            T.Equal(chrome + " --force-uninstall", Guess(chrome, null, null), "uninstall: Chrome gets --force-uninstall");
            string edge = "\"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\120.0.2210.91\\Installer\\setup.exe\" --uninstall --system-level --verbose-logging --force-uninstall";
            T.Equal(edge, Guess(edge, null, null), "uninstall: --force-uninstall is not added twice");
            string brave = "C:\\Program Files\\BraveSoftware\\Brave-Browser\\Application\\120.1.61.109\\Installer\\setup.exe --uninstall --system-level";
            T.Equal("\"C:\\Program Files\\BraveSoftware\\Brave-Browser\\Application\\120.1.61.109\\Installer\\setup.exe\" --uninstall --system-level --force-uninstall", Guess(brave, null, null), "uninstall: Brave, unquoted path with spaces");
            string vivaldi = "\"C:\\Program Files\\Vivaldi\\Application\\6.5.3206.50\\Installer\\setup.exe\" --uninstall";
            T.Equal(vivaldi + " --force-uninstall", Guess(vivaldi, null, null), "uninstall: Vivaldi");
            string other = "\"C:\\Demo\\setup.exe\" --uninstall";
            T.Check(!Guess(other, null, null).Contains("--force-uninstall"), "uninstall: a setup.exe outside an Installer folder is left alone");
            string note;
            UninstallGuess.FromStrings(chrome, null, null, out note);
            T.Check(note != null && note.Contains("Chromium"), "uninstall: Chromium note");
        }

        static void Msi()
        {
            string expected = "msiexec /x " + Code + " /qn /norestart";
            T.Equal(expected, Guess("MsiExec.exe /X" + Code, null, Code), "uninstall: MSI from the product code");
            T.Equal(expected, Guess("MsiExec.exe /I" + Code, null, null), "uninstall: /I becomes /X");
            T.Equal(expected, Guess("\"C:\\Windows\\System32\\msiexec.exe\" /I " + Code.ToLowerInvariant(), null, null), "uninstall: quoted msiexec, lower-case code");
            T.Equal(expected, Guess("MsiExec.exe /X" + Code, "other.exe /quiet", null), "uninstall: MSI wins over a quiet string");
            string note;
            UninstallGuess.FromStrings("MsiExec.exe /I" + Code, null, null, out note);
            T.Check(note != null && note.Contains("product code"), "uninstall: MSI note");
            T.Equal(Code, UninstallGuess.MsiCodeFrom("msiexec /i {6f1c2a40-5b7d-4e19-9a3c-0d8e1f2b3c4d} /qn"), "uninstall: code is upper-cased");
            T.Check(UninstallGuess.MsiCodeFrom("C:\\x\\setup.exe /remove {6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D}") == null, "uninstall: a code without msiexec is not an MSI");
        }

        static void Quiet()
        {
            T.Equal("\"C:\\Program Files\\Example Notes\\remove.exe\" --silent", Guess("\"C:\\Program Files\\Example Notes\\remove.exe\"", "\"C:\\Program Files\\Example Notes\\remove.exe\" --silent", null), "uninstall: quiet string is used");
            T.Equal("x.exe /q", Guess("x.exe", "  x.exe /q ", null), "uninstall: quiet string is trimmed");
        }

        static void Inno()
        {
            string want = "\"C:\\Program Files (x86)\\Sample Sync\\unins000.exe\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
            T.Equal(want, Guess("\"C:\\Program Files (x86)\\Sample Sync\\unins000.exe\"", null, null), "uninstall: Inno quoted");
            T.Equal(want, Guess("C:\\Program Files (x86)\\Sample Sync\\unins000.exe", null, null), "uninstall: Inno unquoted path with spaces");
            T.Equal(want, Guess("\"C:\\Program Files (x86)\\Sample Sync\\unins000.exe\" /SILENT", null, null), "uninstall: Inno old arguments are replaced");
            T.Equal("\"C:\\x\\unins.exe\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART", Guess("C:\\x\\unins.exe /allusers", null, null), "uninstall: unins.exe without digits");
        }

        static void Nsis()
        {
            T.Equal("\"C:\\Program Files\\Demo Viewer\\uninst.exe\" /S", Guess("\"C:\\Program Files\\Demo Viewer\\uninst.exe\"", null, null), "uninstall: NSIS uninst.exe");
            T.Equal("\"C:\\Program Files\\Demo Viewer\\Uninstall.exe\" /S", Guess("C:\\Program Files\\Demo Viewer\\Uninstall.exe", null, null), "uninstall: NSIS Uninstall.exe unquoted");
            T.Equal("\"C:\\Demo\\uninstall-demo.exe\" /S", Guess("\"C:\\Demo\\uninstall-demo.exe\" /something", null, null), "uninstall: NSIS Uninstall-name.exe");
        }

        static void Burn()
        {
            string cmd = "\"C:\\ProgramData\\Package Cache\\{AB12CD34-0000-4000-8000-0123456789AB}\\ExampleSetup.exe\" /uninstall";
            T.Equal(cmd + " /quiet /norestart", Guess(cmd, null, null), "uninstall: WiX Burn");
            string unq = "C:\\ProgramData\\Package Cache\\{AB12CD34-0000-4000-8000-0123456789AB}\\ExampleSetup.exe /uninstall";
            T.Equal("\"C:\\ProgramData\\Package Cache\\{AB12CD34-0000-4000-8000-0123456789AB}\\ExampleSetup.exe\" /uninstall /quiet /norestart", Guess(unq, null, null), "uninstall: WiX Burn unquoted path");
        }

        static void Squirrel()
        {
            T.Equal("\"C:\\Users\\alex\\AppData\\Local\\SampleChat\\Update.exe\" --uninstall -s",
                Guess("C:\\Users\\alex\\AppData\\Local\\SampleChat\\Update.exe --uninstall", null, null), "uninstall: Squirrel");
            T.Equal("\"C:\\Users\\alex\\AppData\\Local\\SampleChat\\Update.exe\" --uninstall -s", Guess("\"C:\\Users\\alex\\AppData\\Local\\SampleChat\\Update.exe\" --uninstall", null, null), "uninstall: Squirrel quoted");
        }

        static void InstallShield()
        {
            string cmd = "\"C:\\Program Files (x86)\\InstallShield Installation Information\\{AB12CD34-0000-4000-8000-0123456789AB}\\setup.exe\" -runfromtemp -l0x0409 -removeonly";
            string note;
            string got = UninstallGuess.FromStrings(cmd, null, null, out note);
            T.Equal(cmd, got, "uninstall: InstallShield keeps its command");
            T.Check(note != null && note.Contains("response file"), "uninstall: InstallShield note names the response file");
            T.Equal("C:\\Demo\\setup.exe -remove", Guess("C:\\Demo\\setup.exe -remove", null, null), "uninstall: setup.exe -remove");
        }

        static void Unknown()
        {
            string note;
            string got = UninstallGuess.FromStrings("C:\\Demo\\remove-demo.exe /x", null, null, out note);
            T.Equal("C:\\Demo\\remove-demo.exe /x", got, "uninstall: unknown string is kept");
            T.Check(note != null && note.Contains("Sandbox"), "uninstall: unknown string says to test it");
            T.Check(Guess(null, null, null) == null, "uninstall: nothing gives null");
            UninstallGuess.FromStrings("", null, null, out note);
            T.Check(note != null && note.Contains("no uninstall string"), "uninstall: nothing gives a note");
            UninstallGuess.For(null, out note);
            T.Check(note != null, "uninstall: null app gives a note");
        }

        static void Splitting()
        {
            string exe, args;
            UninstallGuess.Split("\"C:\\a b\\u.exe\" /S /x", out exe, out args);
            T.Equal("C:\\a b\\u.exe", exe, "split: quoted program");
            T.Equal("/S /x", args, "split: quoted arguments");
            UninstallGuess.Split("C:\\a b\\u.exe /S", out exe, out args);
            T.Equal("C:\\a b\\u.exe", exe, "split: unquoted program with a space");
            T.Equal("/S", args, "split: unquoted arguments");
            UninstallGuess.Split("C:\\a.exe.bak\\u.exe", out exe, out args);
            T.Equal("C:\\a.exe.bak\\u.exe", exe, "split: .exe inside a name is not the end");
            UninstallGuess.Split("uninstall --force", out exe, out args);
            T.Equal("uninstall", exe, "split: no .exe uses the first word");
            T.Equal("--force", args, "split: no .exe arguments");
            UninstallGuess.Split("", out exe, out args);
            T.Equal("", exe, "split: empty");
            UninstallGuess.Split("\"C:\\broken path", out exe, out args);
            T.Equal("C:\\broken path", exe, "split: a missing closing quote");
        }

        static void FromApp()
        {
            InstalledApp a = new InstalledApp();
            a.IsMsi = true;
            a.ProductCode = Code;
            string note;
            T.Equal("msiexec /x " + Code + " /qn /norestart", UninstallGuess.For(a, out note), "uninstall: For uses the product code of an MSI app");
            InstalledApp b = new InstalledApp();
            b.UninstallString = "C:\\Demo\\uninst.exe";
            T.Equal("\"C:\\Demo\\uninst.exe\" /S", UninstallGuess.For(b, out note), "uninstall: For uses the uninstall string");
        }
    }
}
