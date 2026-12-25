// Placeholder: package P2 replaces this file.
namespace PackVice
{
    using System.Windows.Forms;

    public sealed class CaptureSettings : ISettingsSection
    {
        public string Id { get { return "capture"; } }
        public string Title { get { return "Capture an install"; } }
        public string Summary { get { return "What a capture leaves out."; } }
        public string Keywords { get { return "capture repackage exclusions snapshot msix"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            g.Note("Coming in this version.");
            return g;
        }
    }
}
