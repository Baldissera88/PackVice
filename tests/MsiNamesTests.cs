namespace PackVice.Tests
{
    public static class MsiNamesTests
    {
        public static void Run()
        {
            T.Equal("Example.ico", MsiNames.FromFile(@"C:\Icons\Example.ico"), "name: a plain file name is kept");
            T.Equal("Example_App.ico", MsiNames.FromFile(@"C:\Icons\Example App.ico"), "name: a space becomes an underscore");
            T.Equal("_7zip.ico", MsiNames.FromFile("7zip.ico"), "name: never starts with a digit");
            T.Equal("_.ico", MsiNames.FromFile(".ico"), "name: never starts with a period");
            T.Equal("File", MsiNames.FromFile(""), "name: empty");
            T.Equal(72, MsiNames.FromFile(new string('a', 100) + ".ico").Length, "name: at most 72 characters");
        }
    }
}
