namespace PackVice
{
    using System.Windows.Forms;

    // Settings > Test before publish.
    public sealed class TestGateSettings : ISettingsSection
    {
        public string Id { get { return "testgate"; } }
        public string Title { get { return "Test before publish"; } }
        public string Summary { get { return "Whether a package needs a passed test before it is published."; } }
        public string Keywords { get { return "test gate publish passed required"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            g.Note("Publish to Intune asks for a passed test of exactly the package you publish: install, detection, uninstall and detection again.");
            CheckBox allow = Ui.Check("Allow publishing without a passed test (PackVice asks first)", TestGate.OverrideAllowed);
            allow.Enabled = !TestGate.Locked;
            allow.CheckedChanged += delegate { TestGate.Store.Set(PrefKeys.PublishWithoutTest, allow.Checked ? "1" : "0"); };
            g.Add(null, allow);
            if (TestGate.Locked) g.Note("Your organization requires a passed test.");
            return g;
        }
    }
}
