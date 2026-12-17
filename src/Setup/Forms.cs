using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RiffampSetup;

/// <summary>The dark look of Riffamp's own windows (navy panels, green display text).</summary>
static class Theme
{
    public static readonly Color Back = Color.FromArgb(34, 34, 50), Display = Color.FromArgb(12, 12, 20),
        Text = Color.FromArgb(225, 225, 235), Dim = Color.FromArgb(150, 150, 172), Green = Color.FromArgb(0, 226, 0),
        Button = Color.FromArgb(56, 56, 84), Edge = Color.FromArgb(92, 92, 130);

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    public static void Apply(Form f)
    {
        f.AutoScaleMode = AutoScaleMode.Dpi;
        f.AutoScaleDimensions = new SizeF(96, 96);
        f.Font = new Font("Segoe UI", 9.5f);
        f.BackColor = Back;
        f.ForeColor = Text;
        f.FormBorderStyle = FormBorderStyle.FixedDialog;
        f.MaximizeBox = f.MinimizeBox = false;
        f.StartPosition = FormStartPosition.CenterScreen;
        f.AutoSize = true;
        f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        // a dark title bar too (Windows 10 2004+; ignored before)
        f.HandleCreated += (_, _) => { int on = 1; try { DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch { } };
    }

    public static Button Btn(string text)
    {
        var b = new Button
        {
            Text = text, FlatStyle = FlatStyle.Flat, BackColor = Button, ForeColor = Text, AutoSize = true,
            MinimumSize = new Size(92, 30), Margin = new Padding(6, 0, 0, 0), UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderColor = Edge;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(72, 72, 108);
        return b;
    }

    public static CheckBox Check(string text, bool on) =>
        new CheckBox { Text = text, Checked = on, AutoSize = true, ForeColor = Text, Margin = new Padding(0, 4, 0, 0) };

    public static Label Label(string text, Color? color = null) =>
        new Label { Text = text, AutoSize = true, ForeColor = color ?? Text, MaximumSize = new Size(440, 0), Margin = new Padding(0, 0, 0, 8) };

    /// <summary>The green-on-black title, like the player's display.</summary>
    public static Control Header(string line2)
    {
        var p = new Panel { Height = 64, Dock = DockStyle.Top, BackColor = Display, Margin = new Padding(0, 0, 0, 12) };
        p.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            float s = p.DeviceDpi / 96f;
            using (var big = new Font("Segoe UI", 18f, FontStyle.Bold))
            using (var green = new SolidBrush(Green))
                g.DrawString("RIFFAMP", big, green, 14 * s, 6 * s);
            using (var small = new Font("Segoe UI", 9f))
            using (var dim = new SolidBrush(Dim))
                g.DrawString(line2, small, dim, 16 * s, 40 * s);
            using var edge = new Pen(Edge);
            g.DrawLine(edge, 0, p.Height - 1, p.Width, p.Height - 1);
        };
        return p;
    }

    /// <summary>The window's body: a column of rows, with the buttons at the bottom right.</summary>
    public static TableLayoutPanel Body(Form f, string line2, out FlowLayoutPanel buttons)
    {
        var outer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, Padding = new Padding(0), Margin = new Padding(0) };
        outer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var header = Header(line2);
        header.Dock = DockStyle.Fill;
        header.Margin = new Padding(0);
        outer.Controls.Add(header);
        var body = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(18, 4, 18, 8), Dock = DockStyle.Fill, MinimumSize = new Size(480, 0) };
        outer.Controls.Add(body);
        buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(12, 6, 18, 14), WrapContents = false };
        outer.Controls.Add(buttons);
        f.Controls.Add(outer);
        return body;
    }
}

/// <summary>A message in Riffamp's style (instead of a plain message box).</summary>
sealed class Note : Form
{
    Note(string title, string text, bool ask)
    {
        Theme.Apply(this);
        Text = title;
        var body = Theme.Body(this, title, out var buttons);
        body.Controls.Add(Theme.Label(text));
        var ok = Theme.Btn(ask ? "Yes" : "OK");
        ok.DialogResult = DialogResult.Yes;
        if (ask)
        {
            var no = Theme.Btn("No");
            no.DialogResult = DialogResult.No;
            buttons.Controls.Add(no);
            CancelButton = no;
        }
        else CancelButton = ok;
        buttons.Controls.Add(ok);
        AcceptButton = ok;
    }

    public static void Show(string title, string text)
    {
        using var n = new Note(title, text, false);
        n.ShowDialog();
    }

    public static bool Ask(string title, string text)
    {
        using var n = new Note(title, text, true);
        return n.ShowDialog() == DialogResult.Yes;
    }
}

sealed class InstallForm : Form
{
    readonly TextBox _dir;
    readonly CheckBox _desktop, _start;
    readonly ProgressBar _bar;
    readonly Label _status;
    readonly Button _go, _cancel, _browse;
    bool _done;

    public InstallForm(string dir)
    {
        Theme.Apply(this);
        Text = $"Riffamp {Setup.Version} Setup";
        string platform = Setup.Platform();
        var body = Theme.Body(this, $"Version {Setup.Version} · {(platform == "win-arm64" ? "Windows on ARM" : "Windows x64")}", out var buttons);

        body.Controls.Add(Theme.Label("Riffamp will be installed for your user account. No administrator rights are needed, and .NET comes with it."));
        body.Controls.Add(Theme.Label("Install folder:", Theme.Dim));
        var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 6) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _dir = new TextBox { Text = dir, Dock = DockStyle.Fill, BackColor = Theme.Display, ForeColor = Theme.Green, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 3, 0, 0) };
        _browse = Theme.Btn("Browse...");
        _browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { Description = "Where to install Riffamp", SelectedPath = _dir.Text };
            if (d.ShowDialog(this) == DialogResult.OK) _dir.Text = Setup.FolderFor(d.SelectedPath);
        };
        row.Controls.Add(_dir, 0, 0);
        row.Controls.Add(_browse, 1, 0);
        body.Controls.Add(row);
        _desktop = Theme.Check("Create a desktop shortcut", false);
        _start = Theme.Check("Start Riffamp when done", true);
        body.Controls.Add(_desktop);
        body.Controls.Add(_start);
        _bar = new ProgressBar { Dock = DockStyle.Fill, Height = 14, Visible = false, Margin = new Padding(0, 12, 0, 2) };
        _status = Theme.Label("", Theme.Dim);
        body.Controls.Add(_bar);
        body.Controls.Add(_status);

        _go = Theme.Btn("Install");
        _cancel = Theme.Btn("Cancel");
        _go.Click += async (_, _) => await Go();
        _cancel.Click += (_, _) => Close();
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_go);
        AcceptButton = _go;
        CancelButton = _cancel;
        ActiveControl = _go;
        if (platform == null)
        {
            _status.Text = "Riffamp needs 64-bit Windows (x64 or ARM64).";
            _go.Enabled = false;
        }
    }

    async Task Go()
    {
        if (_done) { Close(); return; }
        string dir = _dir.Text.Trim();
        bool desktop = _desktop.Checked;
        _go.Enabled = _cancel.Enabled = _browse.Enabled = _dir.Enabled = _desktop.Enabled = false;
        _bar.Visible = true;
        var progress = new Progress<(int pct, string text)>(p => { _bar.Value = Math.Min(100, p.pct); _status.Text = p.text; });
        IProgress<(int, string)> report = progress;
        try
        {
            await Task.Run(() => Setup.Install(dir, desktop, (pct, text) => report.Report((pct, text))));
            _done = true;
            if (_start.Checked) { Setup.Launch(dir); Close(); return; }
            _go.Text = "Close";
            _go.Enabled = true;
            _start.Enabled = false;
        }
        catch (Exception e)
        {
            _bar.Visible = false;
            _status.Text = "";
            Note.Show("Riffamp Setup", "Riffamp could not be installed:\n\n" + e.Message);
            _go.Enabled = _cancel.Enabled = _browse.Enabled = _dir.Enabled = _desktop.Enabled = true;
        }
    }
}

sealed class UninstallForm : Form
{
    readonly CheckBox _data;
    readonly Label _status;
    readonly Button _go, _cancel;
    readonly string _dir;
    bool _done;

    public UninstallForm(string dir)
    {
        _dir = dir;
        Theme.Apply(this);
        Text = "Uninstall Riffamp";
        var body = Theme.Body(this, "Uninstall", out var buttons);
        body.Controls.Add(Theme.Label($"Remove Riffamp from {dir}?"));
        _data = Theme.Check("Also delete my settings, library, playlists and YouTube sign-in", false);
        body.Controls.Add(_data);
        _status = Theme.Label("", Theme.Dim);
        _status.Margin = new Padding(0, 12, 0, 0);
        body.Controls.Add(_status);
        _go = Theme.Btn("Uninstall");
        _cancel = Theme.Btn("Cancel");
        _go.Click += async (_, _) => await Go();
        _cancel.Click += (_, _) => Close();
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_go);
        CancelButton = _cancel;
    }

    async Task Go()
    {
        if (_done) { Close(); return; }
        bool data = _data.Checked;
        _go.Enabled = _cancel.Enabled = _data.Enabled = false;
        var progress = new Progress<string>(t => _status.Text = t);
        IProgress<string> report = progress;
        try
        {
            await Task.Run(() => Setup.Uninstall(_dir, data, t => report.Report(t)));
            _done = true;
            _go.Text = "Close";
            _go.Enabled = true;
        }
        catch (Exception e)
        {
            _status.Text = "";
            Note.Show("Uninstall Riffamp", "Riffamp could not be removed:\n\n" + e.Message);
            _go.Enabled = _cancel.Enabled = _data.Enabled = true;
        }
    }
}
