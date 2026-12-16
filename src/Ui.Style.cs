namespace PackVice
{
    using System;
    using System.Drawing;
    using System.Runtime.CompilerServices;
    using System.Windows.Forms;

    // Gives standard WinForms controls the colours of the theme, so a page built from a TextBox, a Button or a
    // DataGridView looks like the rest of the window. Controls that paint themselves (IThemed) get ApplyTheme instead.
    public static class UiStyle
    {
        // The theme the last Apply used. Handles that are created later read it.
        static bool dark;
        static readonly ConditionalWeakTable<Control, object> hooked = new ConditionalWeakTable<Control, object>();

        public static void Apply(Control root, Theme t)
        {
            if (root == null || t == null) return;
            dark = t.IsDark;
            Current = t;
            t.Activate();
            Walk(root, t, true);
        }

        static void Walk(Control c, Theme t, bool isRoot)
        {
            bool descend = true;
            IThemed th = c as IThemed;
            if (th != null && !isRoot)
            {
                th.ApplyTheme(t);
                // Panels that are themed by their own class still hold standard controls.
                descend = c is Panel || c is SettingRow;
            }
            else if (!isRoot) descend = Style(c, t);
            if (!descend) return;
            foreach (Control k in c.Controls) Walk(k, t, false);
        }

        // Returns false when the children of the control must be left alone.
        static bool Style(Control c, Theme t)
        {
            if (c is ThemedScroll) return false;
            Button b = c as Button;
            if (b != null) { StyleButton(b, t); return false; }
            TextBox tb = c as TextBox;
            if (tb != null)
            {
                tb.BackColor = tb.ReadOnly && !tb.Multiline ? t.CardAlt : t.Field;
                tb.ForeColor = t.Text;
                if (tb.BorderStyle == BorderStyle.Fixed3D) tb.BorderStyle = BorderStyle.FixedSingle;
                if (tb.Multiline) DarkScroll(tb);
                return false;
            }
            ComboBox cb = c as ComboBox;
            if (cb != null)
            {
                cb.BackColor = t.Field;
                cb.ForeColor = t.Text;
                cb.FlatStyle = FlatStyle.Flat;
                return false;
            }
            NumericUpDown nu = c as NumericUpDown;
            if (nu != null)
            {
                nu.BackColor = t.Field;
                nu.ForeColor = t.Text;
                return false;
            }
            CheckBox ck = c as CheckBox;
            if (ck != null)
            {
                ck.ForeColor = t.Text;
                ck.BackColor = Color.Transparent;
                ck.FlatStyle = FlatStyle.Flat;
                ck.FlatAppearance.BorderColor = t.Text3;
                ck.FlatAppearance.CheckedBackColor = t.AccentSoft;
                ck.FlatAppearance.MouseOverBackColor = t.Hover.A == 0 ? t.Field : Theme.Over(t.Bg, t.Hover);
                return false;
            }
            RadioButton rb = c as RadioButton;
            if (rb != null)
            {
                rb.ForeColor = t.Text;
                rb.BackColor = Color.Transparent;
                rb.FlatStyle = FlatStyle.Flat;
                rb.FlatAppearance.BorderColor = t.Text3;
                rb.FlatAppearance.CheckedBackColor = t.AccentSoft;
                return false;
            }
            LinkLabel ll = c as LinkLabel;
            if (ll != null)
            {
                ll.LinkColor = t.Accent;
                ll.ActiveLinkColor = t.AccentHover;
                ll.VisitedLinkColor = t.Accent;
                ll.ForeColor = t.Text;
                ll.BackColor = Color.Transparent;
                return false;
            }
            Label l = c as Label;
            if (l != null)
            {
                l.BackColor = Color.Transparent;
                string tag = l.Tag as string;
                l.ForeColor = tag == "muted" ? t.Text2 : tag == "warn" ? t.WarnFg : t.Text;
                return false;
            }
            GroupBox gb = c as GroupBox;
            if (gb != null)
            {
                gb.ForeColor = t.Text;
                gb.BackColor = t.Bg;
                return true;
            }
            ToolStrip ts = c as ToolStrip;
            if (ts != null)
            {
                MenuRenderer mr = new MenuRenderer();
                mr.Theme = t;
                ts.Renderer = mr;
                ts.BackColor = t.Bg;
                ts.ForeColor = t.Text;
                return false;
            }
            DataGridView dg = c as DataGridView;
            if (dg != null) { StyleGrid(dg, t); return false; }
            ListView lv = c as ListView;
            if (lv != null) { StyleList(lv, t); return false; }
            TreeView tv = c as TreeView;
            if (tv != null)
            {
                tv.BackColor = t.Card;
                tv.ForeColor = t.Text;
                tv.LineColor = t.Divider;
                tv.BorderStyle = BorderStyle.FixedSingle;
                DarkScroll(tv);
                return false;
            }
            ListBox lb = c as ListBox;
            if (lb != null)
            {
                lb.BackColor = t.Card;
                lb.ForeColor = t.Text;
                lb.BorderStyle = BorderStyle.FixedSingle;
                DarkScroll(lb);
                return false;
            }
            RichTextBox rt = c as RichTextBox;
            if (rt != null)
            {
                rt.BackColor = t.Field;
                rt.ForeColor = t.Text;
                DarkScroll(rt);
                return false;
            }
            TabControl tc = c as TabControl;
            if (tc != null)
            {
                foreach (TabPage p in tc.TabPages) { p.BackColor = t.Bg; p.ForeColor = t.Text; }
                return true;
            }
            SplitContainer sc = c as SplitContainer;
            if (sc != null)
            {
                sc.BackColor = t.Divider;
                sc.Panel1.BackColor = t.Bg;
                sc.Panel2.BackColor = t.Bg;
                return true;
            }
            if (c is SplitterPanel) return true;
            if (c is Panel || c is TableLayoutPanel || c is FlowLayoutPanel || c is UserControl)
            {
                c.BackColor = (c.Tag as string) == "card" ? t.Card : t.Bg;
                c.ForeColor = t.Text;
                return true;
            }
            return true;
        }

        static void StyleButton(Button b, Theme t)
        {
            bool primary = (b.Tag as string) == "primary";
            b.UseVisualStyleBackColor = false;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            if (primary)
            {
                b.BackColor = t.Accent;
                b.ForeColor = t.OnAccent;
                b.FlatAppearance.BorderColor = t.Accent;
                b.FlatAppearance.MouseOverBackColor = t.AccentHover;
                b.FlatAppearance.MouseDownBackColor = Theme.Mix(t.Accent, t.Bg, 0.2f);
            }
            else
            {
                b.BackColor = t.CardAlt;
                b.ForeColor = t.Text;
                b.FlatAppearance.BorderColor = t.Stroke;
                b.FlatAppearance.MouseOverBackColor = Theme.Over(t.CardAlt, t.Hover);
                b.FlatAppearance.MouseDownBackColor = Theme.Over(t.CardAlt, t.Pressed);
            }
        }

        static void StyleGrid(DataGridView g, Theme t)
        {
            g.EnableHeadersVisualStyles = false;
            g.BackgroundColor = t.Card;
            g.GridColor = t.Divider;
            g.BorderStyle = BorderStyle.None;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            DataGridViewCellStyle head = new DataGridViewCellStyle();
            head.BackColor = t.Header;
            head.ForeColor = t.Text2;
            head.SelectionBackColor = t.Header;
            head.SelectionForeColor = t.Text2;
            head.Font = Fonts.UiSemibold;
            g.ColumnHeadersDefaultCellStyle = head;
            g.RowHeadersDefaultCellStyle = head;
            DataGridViewCellStyle cell = new DataGridViewCellStyle();
            cell.BackColor = t.Card;
            cell.ForeColor = t.Text;
            cell.SelectionBackColor = t.AccentSoft;
            cell.SelectionForeColor = t.Text;
            cell.Font = g.Font;
            g.DefaultCellStyle = cell;
            DataGridViewCellStyle alt = new DataGridViewCellStyle(cell);
            alt.BackColor = t.Zebra;
            g.AlternatingRowsDefaultCellStyle = alt;
            DarkScroll(g);
        }

        static void StyleList(ListView lv, Theme t)
        {
            lv.BackColor = t.Card;
            lv.ForeColor = t.Text;
            lv.BorderStyle = BorderStyle.FixedSingle;
            DarkScroll(lv);
            if (lv.View != View.Details) return;
            if ((lv.Tag as string) != "themed")
            {
                lv.OwnerDraw = true;
                lv.DrawColumnHeader += delegate (object s, DrawListViewColumnHeaderEventArgs e)
                {
                    Theme th = ThemeOf(lv);
                    using (SolidBrush br = new SolidBrush(th.Header)) e.Graphics.FillRectangle(br, e.Bounds);
                    using (Pen p = new Pen(th.Divider)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                    Draw.Text(e.Graphics, e.Header.Text, Fonts.UiSemibold, new Rectangle(e.Bounds.X + Dpi.S(6), e.Bounds.Y, Math.Max(0, e.Bounds.Width - Dpi.S(8)), e.Bounds.Height), th.Text2, Draw.Line);
                };
                lv.DrawItem += delegate (object s, DrawListViewItemEventArgs e) { e.DrawDefault = lv.View != View.Details; };
                lv.DrawSubItem += delegate (object s, DrawListViewSubItemEventArgs e)
                {
                    Theme th = ThemeOf(lv);
                    bool sel = e.Item.Selected;
                    Color back = sel ? th.AccentSoft : (e.Item.BackColor.IsEmpty || e.Item.BackColor == SystemColors.Window ? th.Card : e.Item.BackColor);
                    using (SolidBrush br = new SolidBrush(back)) e.Graphics.FillRectangle(br, e.Bounds);
                    Rectangle r = e.Bounds;
                    if (e.ColumnIndex == 0 && lv.SmallImageList != null && e.Item.ImageIndex >= 0)
                    {
                        Image im = lv.SmallImageList.Images[e.Item.ImageIndex];
                        e.Graphics.DrawImage(im, r.X + 2, r.Y + Math.Max(0, (r.Height - im.Height) / 2), im.Width, im.Height);
                        r = new Rectangle(r.X + im.Width + 4, r.Y, Math.Max(0, r.Width - im.Width - 4), r.Height);
                    }
                    Color fore = e.Item.ForeColor.IsEmpty || e.Item.ForeColor == SystemColors.WindowText ? th.Text : e.Item.ForeColor;
                    Draw.Text(e.Graphics, e.SubItem.Text, lv.Font, new Rectangle(r.X + Dpi.S(4), r.Y, Math.Max(0, r.Width - Dpi.S(6)), r.Height), fore, Draw.Line);
                };
                lv.Tag = "themed";
            }
            lv.Invalidate();
        }

        // The theme a list view was last given, for its header drawing.
        static Theme ThemeOf(Control c)
        {
            return Current ?? Theme.Light();
        }

        // The theme of the window, set by the shell.
        public static Theme Current;

        static void DarkScroll(Control c)
        {
            object o;
            if (!hooked.TryGetValue(c, out o))
            {
                hooked.Add(c, c);
                c.HandleCreated += delegate { NativeMethods.ScrollTheme(c, dark); };
            }
            if (c.IsHandleCreated) NativeMethods.ScrollTheme(c, dark);
        }
    }
}
