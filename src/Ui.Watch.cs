// Placeholder: package P4 replaces this file.
namespace PackVice
{
    using System.Windows.Forms;

    public sealed class WatchPage : ToolPage
    {
        public override string Id { get { return PageIds.Watch; } }
        public override string Title { get { return "Update watch"; } }
        public override string Hint { get { return PageRegistry.Find(PageIds.Watch).Hint; } }

        public WatchPage()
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
