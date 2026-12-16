namespace PackVice.Tests
{
    using PackVice;

    public static class WrapCommandTests
    {
        public static void Run()
        {
            T.Equal("/S", MsiProject.ArgumentsAfter("7z2606.exe /S", "7z2606.exe"), "wrap: the setup file name is taken off");
            T.Equal("/S", MsiProject.ArgumentsAfter("\"7z2606.exe\" /S", "7z2606.exe"), "wrap: a quoted setup file name is taken off");
            T.Equal("/VERYSILENT /NORESTART", MsiProject.ArgumentsAfter("\"C:\\Downloads\\Example Setup.exe\" /VERYSILENT /NORESTART", "Example Setup.exe"), "wrap: a quoted path with spaces");
            T.Equal("/S", MsiProject.ArgumentsAfter("C:\\Downloads\\setup.exe /S", "SETUP.EXE"), "wrap: a path, case does not matter");
            T.Equal("/S", MsiProject.ArgumentsAfter("[INSTALLDIR]setup.exe /S", "setup.exe"), "wrap: an [INSTALLDIR] command");
            T.Equal("", MsiProject.ArgumentsAfter("setup.exe", "setup.exe"), "wrap: no arguments");
            T.Equal(null, MsiProject.ArgumentsAfter("cmd /c setup.exe /S", "setup.exe"), "wrap: another program is left alone");
            T.Equal(null, MsiProject.ArgumentsAfter(null, "setup.exe"), "wrap: no command");
            T.Equal("\"[INSTALLDIR]7z2606.exe\" /S", MsiProject.CommandFor("7z2606.exe", MsiProject.ArgumentsAfter("7z2606.exe /S", "7z2606.exe")), "wrap: the MSI command has the setup file once");
        }
    }
}
