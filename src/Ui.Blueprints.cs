// Placeholder: package P3 replaces this file.
namespace PackVice
{
    using System.Windows.Forms;

    public sealed class BlueprintSettings : ISettingsSection
    {
        public string Id { get { return "blueprints"; } }
        public string Title { get { return "Blueprints"; } }
        public string Summary { get { return "Saved company defaults for new packages."; } }
        public string Keywords { get { return "blueprint template defaults company publisher"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            g.Note("Coming in this version.");
            return g;
        }
    }
}
