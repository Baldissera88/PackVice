// Placeholder: package P1 replaces this file.
namespace PackVice
{
    using System.Windows.Forms;

    public sealed class TestGateSettings : ISettingsSection
    {
        public string Id { get { return "testgate"; } }
        public string Title { get { return "Test before publish"; } }
        public string Summary { get { return "Whether a package needs a passed test before it is published."; } }
        public string Keywords { get { return "test gate publish passed required"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            g.Note("Coming in this version.");
            return g;
        }
    }
}
