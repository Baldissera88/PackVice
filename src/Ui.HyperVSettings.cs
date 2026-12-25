// Placeholder: package P1 replaces this file.
namespace PackVice
{
    using System.Windows.Forms;

    public sealed class HyperVSettings : ISettingsSection
    {
        public string Id { get { return "hyperv"; } }
        public string Title { get { return "Hyper-V"; } }
        public string Summary { get { return "The virtual machine that tests run in."; } }
        public string Keywords { get { return "hyper-v vm virtual machine checkpoint test"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            g.Note("Coming in this version.");
            return g;
        }
    }
}
