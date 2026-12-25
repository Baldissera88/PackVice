// Placeholder: package P4 replaces this file.
namespace PackVice
{
    using System.Windows.Forms;

    public sealed class AutomationSettings : ISettingsSection
    {
        public string Id { get { return "automation"; } }
        public string Title { get { return "Automation"; } }
        public string Summary { get { return "Sign-in for scheduled and command line use."; } }
        public string Keywords { get { return "automation command line app sign-in secret certificate schedule"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            g.Note("Coming in this version.");
            return g;
        }
    }
}
