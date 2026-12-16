namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;

    public static class T
    {
        public static int Passed, Failed, Skipped;

        public static void Check(bool ok, string what)
        {
            if (ok) Passed++;
            else
            {
                Failed++;
                Console.WriteLine("FAIL: " + what);
            }
        }

        public static void Equal(object expected, object actual, string what)
        {
            Check(Equals(expected, actual), what + ": expected " + (expected ?? "null") + ", got " + (actual ?? "null"));
        }

        // For a test that needs a tool that is not here (msibuild, msiinfo, gcab).
        public static void Skip(string what)
        {
            Skipped++;
            Console.WriteLine("SKIP: " + what);
        }
    }

    public static class Harness
    {
        // Finds every public static class in PackVice.Tests whose name ends in Tests and calls its public static Run().
        public static int Main(string[] args)
        {
            List<Type> classes = new List<Type>();
            foreach (Type t in typeof(Harness).Assembly.GetTypes())
            {
                if (t.Namespace != "PackVice.Tests" || !t.IsPublic || !t.IsAbstract || !t.IsSealed) continue;
                if (!t.Name.EndsWith("Tests", StringComparison.Ordinal)) continue;
                classes.Add(t);
            }
            classes.Sort(delegate (Type a, Type b) { return string.CompareOrdinal(a.Name, b.Name); });
            foreach (Type t in classes)
            {
                MethodInfo run = t.GetMethod("Run", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (run == null) continue;
                try { run.Invoke(null, null); }
                catch (TargetInvocationException ex)
                {
                    T.Failed++;
                    Console.WriteLine("FAIL: " + t.Name + " threw " + (ex.InnerException ?? ex));
                }
            }
            Console.WriteLine(T.Passed + " passed, " + T.Failed + " failed" + (T.Skipped > 0 ? ", " + T.Skipped + " skipped" : ""));
            if (T.Failed == 0) Console.WriteLine("ALL TESTS PASSED");
            return T.Failed == 0 ? 0 : 1;
        }
    }
}
