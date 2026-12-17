namespace PackVice.Tests
{
    using System.Collections.Generic;
    using PackVice;

    public static class FileAssocTests
    {
        public static void Run()
        {
            Dictionary<string, string> reg = new Dictionary<string, string>();
            string fe = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\";
            reg[fe + @".msi\UserChoice"] = "PackVice.Package";
            reg[fe + @".exe\UserChoiceLatest"] = "Applications\\PackVice.exe";
            reg[fe + @".bat\UserChoice"] = "batfile";
            List<string> deleted = new List<string>();
            System.Func<string, string> oldRead = FileAssocRepair.ReadProgId;
            System.Action<string> oldDelete = FileAssocRepair.DeleteKey;
            try
            {
                FileAssocRepair.ReadProgId = delegate (string p) { string v; return reg.TryGetValue(p, out v) ? v : null; };
                FileAssocRepair.DeleteKey = delegate (string p) { deleted.Add(p); reg.Remove(p); };
                List<string> bad = FileAssocRepair.Hijacked();
                T.Check(bad.Contains(".msi") && bad.Contains(".exe") && !bad.Contains(".bat"), "assoc: .msi and .exe opened with PackVice are found, .bat is not");
                FileAssocRepair.Repair(bad);
                T.Check(deleted.Contains(fe + @".msi\UserChoice") && deleted.Contains(fe + @".exe\UserChoiceLatest"), "assoc: the PackVice choices are removed");
                T.Check(!deleted.Contains(fe + @".bat\UserChoice"), "assoc: other choices are left alone");
                T.Equal(0, FileAssocRepair.Hijacked().Count, "assoc: nothing is left after the repair");
            }
            finally
            {
                FileAssocRepair.ReadProgId = oldRead;
                FileAssocRepair.DeleteKey = oldDelete;
            }
        }
    }
}
