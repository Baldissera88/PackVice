namespace PackVice
{
    using System;
    using System.Reflection;

    // The test gate as the command line and the update watch use it. TestGate and the store of test records are found by
    // name; without them nothing is published.
    public static class PublishGate
    {
        public const string Missing = "The test gate is not available in this build, so PackVice does not publish from here.";

        // Tests replace both.
        public static Func<ITestRecordStore> Store = FindStore;
        public static Func<string, ITestRecordStore, GateResult> Check = Reflect;

        static ITestRecordStore FindStore()
        {
            Type t = Type.GetType("PackVice.TestRecordStore", false);
            if (t == null) return null;
            const BindingFlags Statics = BindingFlags.Public | BindingFlags.Static;
            PropertyInfo p = t.GetProperty("Default", Statics);
            if (p != null) return p.GetValue(null, null) as ITestRecordStore;
            MethodInfo m = t.GetMethod("Default", Statics, null, Type.EmptyTypes, null);
            if (m != null) return m.Invoke(null, null) as ITestRecordStore;
            return t.GetConstructor(Type.EmptyTypes) == null ? null : Activator.CreateInstance(t) as ITestRecordStore;
        }

        static GateResult Reflect(string fingerprint, ITestRecordStore store)
        {
            Type t = Type.GetType("PackVice.TestGate", false);
            MethodInfo m = t == null ? null : t.GetMethod("Check", BindingFlags.Public | BindingFlags.Static, null,
                new Type[] { typeof(string), typeof(ITestRecordStore) }, null);
            GateResult g = m == null || store == null ? null : m.Invoke(null, new object[] { fingerprint, store }) as GateResult;
            if (g != null) return g;
            GateResult no = new GateResult();
            no.Reason = Missing;
            return no;
        }
    }
}
