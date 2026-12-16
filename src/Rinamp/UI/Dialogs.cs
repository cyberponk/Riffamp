using Rinamp.Core;

namespace Rinamp.UI;

/// <summary>Small Winamp-style dialogs: open URL, jump to time, jump to file.</summary>
public static class Dialogs
{
    static Form NewForm(string title, int w, int h)
    {
        var f = new Form
        {
            Text = title, Icon = SkinForm.AppIcon, Font = new Font("Segoe UI", 9f), AutoScaleMode = AutoScaleMode.Dpi,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(w, h), KeyPreview = true,
        };
        return f;
    }

    static (Button ok, Button cancel) Buttons(Form f, string okText = "OK")
    {
        var ok = new Button { Text = okText, DialogResult = DialogResult.OK, Size = new Size(86, 28) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Size = new Size(86, 28) };
        ok.Location = new Point(f.ClientSize.Width - 2 * 86 - 20, f.ClientSize.Height - 40);
        cancel.Location = new Point(f.ClientSize.Width - 86 - 12, f.ClientSize.Height - 40);
        ok.Anchor = cancel.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
        f.Controls.Add(ok); f.Controls.Add(cancel);
        f.AcceptButton = ok; f.CancelButton = cancel;
        return (ok, cancel);
    }

    /// <summary>Asks for an internet address (a stream or a file on a web server).</summary>
    public static string? AskUrl(IWin32Window owner)
    {
        using var f = NewForm("Open URL", 460, 120);
        f.Controls.Add(new Label { Text = "Address of a stream or an audio file (http, https):", AutoSize = true, Location = new Point(12, 12) });
        var box = new TextBox { Location = new Point(12, 36), Width = 436 };
        if (Clipboard.ContainsText() && SingleInstance.IsUrl(Clipboard.GetText().Trim())) box.Text = Clipboard.GetText().Trim();
        f.Controls.Add(box);
        Buttons(f, "Play");
        return f.ShowDialog(owner) == DialogResult.OK && SingleInstance.IsUrl(box.Text.Trim()) ? box.Text.Trim() : null;
    }

    /// <summary>Asks for a line of text (a playlist's name).</summary>
    public static string? AskText(IWin32Window owner, string title, string label, string value)
    {
        using var f = NewForm(title, 360, 120);
        f.Controls.Add(new Label { Text = label, AutoSize = true, Location = new Point(12, 12) });
        var box = new TextBox { Location = new Point(12, 36), Width = 336, Text = value };
        f.Controls.Add(box);
        Buttons(f);
        f.Shown += (_, _) => box.SelectAll();
        return f.ShowDialog(owner) == DialogResult.OK && box.Text.Trim().Length > 0 ? box.Text.Trim() : null;
    }

    /// <summary>Asks for a time in the song (m:ss, h:mm:ss or seconds).</summary>
    public static TimeSpan? AskTime(IWin32Window owner, TimeSpan now, TimeSpan length)
    {
        using var f = NewForm("Jump to time", 300, 120);
        string Fmt(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        f.Controls.Add(new Label { Text = $"Jump to (song length {Fmt(length)}):", AutoSize = true, Location = new Point(12, 12) });
        var box = new TextBox { Location = new Point(12, 36), Width = 276, Text = Fmt(now) };
        f.Controls.Add(box);
        Buttons(f, "Jump");
        f.Shown += (_, _) => box.SelectAll();
        if (f.ShowDialog(owner) != DialogResult.OK) return null;
        var parts = box.Text.Trim().Split(':');
        double secs = 0;
        foreach (var p in parts)
        {
            if (!double.TryParse(p, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return null;
            secs = secs * 60 + v;
        }
        return TimeSpan.FromSeconds(secs);
    }

    /// <summary>Winamp's "Jump to file" (J): type to filter the playlist, Enter plays.</summary>
    public static int JumpToFile(IWin32Window owner, IReadOnlyList<PlaylistItem> items, int current)
    {
        using var f = NewForm("Jump to file", 520, 420);
        f.FormBorderStyle = FormBorderStyle.Sizable;
        f.MinimumSize = new Size(360, 260);
        var box = new TextBox { Location = new Point(12, 12), Width = 496, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, PlaceholderText = "Type part of a title or file name" };
        var list = new ListBox { Location = new Point(12, 42), Size = new Size(496, 326), IntegralHeight = false, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom };
        f.Controls.Add(box); f.Controls.Add(list);
        Buttons(f, "Play");
        var shown = new List<int>();
        void Fill()
        {
            var words = box.Text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            list.BeginUpdate();
            list.Items.Clear();
            shown.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var text = (it.Display + " " + Path.GetFileName(it.Path)).ToLowerInvariant();
                if (words.All(text.Contains)) { shown.Add(i); list.Items.Add($"{i + 1}. {it.Display}"); }
                if (shown.Count >= 5000) break;
            }
            int sel = shown.IndexOf(current);
            list.SelectedIndex = list.Items.Count == 0 ? -1 : sel >= 0 && words.Length == 0 ? sel : 0;
            list.EndUpdate();
        }
        box.TextChanged += (_, _) => Fill();
        box.KeyDown += (_, e) =>
        {
            if (list.Items.Count == 0) return;
            int d = e.KeyCode switch { Keys.Down => 1, Keys.Up => -1, Keys.PageDown => 10, Keys.PageUp => -10, _ => 0 };
            if (d == 0) return;
            list.SelectedIndex = Math.Clamp(list.SelectedIndex + d, 0, list.Items.Count - 1);
            e.Handled = e.SuppressKeyPress = true;
        };
        list.DoubleClick += (_, _) => { if (list.SelectedIndex >= 0) f.DialogResult = DialogResult.OK; };
        Fill();
        return f.ShowDialog(owner) == DialogResult.OK && list.SelectedIndex >= 0 ? shown[list.SelectedIndex] : -1;
    }
}
