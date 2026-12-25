// Placeholder: package P2 replaces this file.
namespace PackVice
{
    using System.Windows.Forms;

    public sealed class CapturePage : ToolPage
    {
        public override string Id { get { return PageIds.Capture; } }
        public override string Title { get { return "Capture an install"; } }
        public override string Hint { get { return PageRegistry.Find(PageIds.Capture).Hint; } }

        public CapturePage()
        {
            Label note = new Label();
            note.Text = "Coming in this version.";
            note.Tag = "muted";
            note.Dock = DockStyle.Top;
            note.Height = Dpi.S(34);
            Body.Controls.Add(note);
        }
    }
}
