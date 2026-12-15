using Rinamp.Core;

namespace Rinamp.UI;

/// <summary>The playlist editor (pledit.bmp): resizable in 25×29 steps, like the originals.</summary>
public sealed class PlaylistWindow : SkinForm
{
    const int RowH = 13, ListX = 12, ListY = 20, MinW = 275, MinH = 116;

    int _scroll;          // first visible row
    int _anchor = -1;     // shift-click start
    int _focus = -1;      // keyboard cursor
    bool _dragScroll, _resizing, _closePressed;
    Point _resizeStart;
    Size _resizeStartSize;
    Font? _font;
    (string name, int scale) _fontKey;

    public PlaylistWindow(App app) : base(app)
    {
        Text = "Rinamp Playlist";
        SetLogicalSize(Snap(app.S.PlW, MinW, 25), Snap(app.S.PlH, MinH, 29));
        app.Pl.Changed += () => { ClampScroll(); Invalidate(); };
    }

    static int Snap(int v, int min, int step) => min + Math.Max(0, (int)Math.Round((v - min) / (double)step)) * step;

    Playlist Pl => App.Pl;
    int ListW => LW - 32;
    int ListH => LH - 58;
    int VisibleRows => Math.Max(1, ListH / RowH);
    int MaxScroll => Math.Max(0, Pl.Count - VisibleRows);
    Rectangle CloseRect => new(LW - 11, 3, 9, 9);
    Rectangle ScrollRect => new(LW - 15, ListY, 8, ListH);
    Rectangle ResizeRect => new(LW - 20, LH - 20, 20, 20);

    void ClampScroll() => _scroll = Math.Clamp(_scroll, 0, MaxScroll);

    /// <summary>Only the time displays at the bottom changed.</summary>
    public void InvalidateFooter() => InvalidateL(new Rectangle(LW - 150, LH - 38, 150, 38));

    public void EnsureVisible(int i)
    {
        if (i < 0) return;
        if (i < _scroll) _scroll = i;
        else if (i >= _scroll + VisibleRows) _scroll = i - VisibleRows + 1;
        ClampScroll();
        Invalidate();
    }

    // ---------------------------------------------------------------- drawing

    protected override void Render(Graphics g)
    {
        var sk = App.Skin;
        int ay = IsActive ? 0 : 21;

        // top: corners, tiles, and the title piece in the middle
        sk.Draw(g, "pledit", 0, ay, 25, 20, 0, 0);
        for (int x = 25; x < LW - 25; x += 25) sk.Draw(g, "pledit", 127, ay, 25, 20, x, 0);
        sk.Draw(g, "pledit", 26, ay, 100, 20, (LW - 100) / 2, 0);
        sk.Draw(g, "pledit", 153, ay, 25, 20, LW - 25, 0);
        if (_closePressed) sk.Draw(g, "pledit", 52, 42, 9, 9, LW - 11, 3);

        // sides
        for (int y = ListY; y < LH - 38; y += 29)
        {
            sk.Draw(g, "pledit", 0, 42, 12, 29, 0, y);
            sk.Draw(g, "pledit", 31, 42, 20, 29, LW - 20, y);
        }

        // bottom
        sk.Draw(g, "pledit", 0, 72, 125, 38, 0, LH - 38);
        for (int x = 125; x < LW - 150; x += 25) sk.Draw(g, "pledit", 179, 0, 25, 38, x, LH - 38);
        sk.Draw(g, "pledit", 126, 72, 150, 38, LW - 150, LH - 38);

        // list background and selection
        using (var bg = new SolidBrush(sk.PlNormalBg)) g.FillRectangle(bg, ListX, ListY, ListW, ListH);
        using (var sel = new SolidBrush(sk.PlSelectedBg))
            for (int r = 0; r < VisibleRows; r++)
            {
                int i = _scroll + r;
                if (i >= Pl.Count) break;
                if (Pl.Items[i].Selected) g.FillRectangle(sel, ListX, ListY + r * RowH, ListW, RowH);
            }

        // scroll handle
        int travel = ListH - 18;
        int hy = MaxScroll > 0 ? (int)Math.Round(_scroll / (double)MaxScroll * travel) : 0;
        sk.Draw(g, "pledit", _dragScroll ? 61 : 52, 53, 8, 18, LW - 15, ListY + hy);

        // running time: selected / total
        string Fmt(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        var total = Pl.TotalDuration(false);
        var selTime = Pl.TotalDuration(true);
        SkinText.Draw(g, sk, $"{Fmt(selTime)}/{Fmt(total)}", LW - 150 + 7, LH - 38 + 10);
        var pos = App.Engine.State == Core.Audio.PlayState.Stopped ? "" : Fmt(App.Engine.Position);
        SkinText.Draw(g, sk, pos.PadLeft(5), LW - 150 + 66, LH - 38 + 23);
    }

    protected override void RenderOverlay(Graphics g, int s)
    {
        var sk = App.Skin;
        if (_font == null || _fontKey != (sk.PlFont, s))
        {
            _font?.Dispose();
            try { _font = new Font(sk.PlFont, 9.5f * s, GraphicsUnit.Pixel); }
            catch { _font = new Font("Arial", 9.5f * s, GraphicsUnit.Pixel); }
            _fontKey = (sk.PlFont, s);
        }
        const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        int numW = TextRenderer.MeasureText(g, (Pl.Count + ". ").PadLeft(2, '0'), _font, Size.Empty, flags).Width;
        int durW = TextRenderer.MeasureText(g, "00:00:00", _font, Size.Empty, flags).Width;
        var current = Pl.CurrentItem;

        for (int r = 0; r < VisibleRows; r++)
        {
            int i = _scroll + r;
            if (i >= Pl.Count) break;
            var it = Pl.Items[i];
            var color = it == current ? sk.PlCurrent : sk.PlNormal;
            var row = new Rectangle((ListX + 1) * s, (ListY + r * RowH) * s, (ListW - 3) * s, RowH * s);

            string dur = it.Duration is { } d ? (d.TotalHours >= 1 ? $"{(int)d.TotalHours}:{d.Minutes:00}:{d.Seconds:00}" : $"{(int)d.TotalMinutes}:{d.Seconds:00}") : "";
            int dw = dur.Length > 0 ? TextRenderer.MeasureText(g, dur, _font, Size.Empty, flags).Width : 0;

            TextRenderer.DrawText(g, $"{i + 1}.", _font, new Rectangle(row.X, row.Y, numW, row.Height), color, flags | TextFormatFlags.Right);
            var titleRect = new Rectangle(row.X + numW + 2 * s, row.Y, row.Width - numW - Math.Max(dw, durW / 2) - 6 * s, row.Height);
            TextRenderer.DrawText(g, it.Display, _font, titleRect, color, flags | TextFormatFlags.EndEllipsis);
            if (dw > 0) TextRenderer.DrawText(g, dur, _font, new Rectangle(row.Right - dw, row.Y, dw, row.Height), color, flags);
            if (i == _focus && Focused)
                using (var pen = new Pen(color) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
                    g.DrawRectangle(pen, row.X - s, row.Y, row.Width + 2 * s - 1, row.Height - 1);
        }
    }

    // ---------------------------------------------------------------- mouse

    int RowAt(Point p) => p.Y < ListY ? -1 : _scroll + (p.Y - ListY) / RowH;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var p = ToL(e.Location);
        bool inList = p.X >= ListX && p.X < ListX + ListW && p.Y >= ListY && p.Y < ListY + ListH;

        if (e.Button == MouseButtons.Right)
        {
            if (inList)
            {
                int ri = RowAt(p);
                if (ri < Pl.Count && !Pl.Items[ri].Selected) SelectOnly(ri);
                ShowListMenu();
            }
            else App.ShowMainMenu(this, Cursor.Position);
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        if (p.Y < ListY)
        {
            if (In(p, CloseRect)) { _closePressed = true; Invalidate(); }
            else BeginMove();
            return;
        }
        if (In(p, ResizeRect))
        {
            _resizing = true;
            _resizeStart = Cursor.Position;
            _resizeStartSize = new Size(LW, LH);
            return;
        }
        if (In(p, ScrollRect)) { _dragScroll = true; ScrollTo(p.Y); return; }
        if (inList) { ClickRow(RowAt(p), e.Clicks >= 2); return; }

        int by = LH - 30;
        if (In(p, new Rectangle(14, by, 22, 18))) ShowMenu(App.FillAddMenu);
        else if (In(p, new Rectangle(43, by, 22, 18))) ShowMenu(FillRemoveMenu);
        else if (In(p, new Rectangle(72, by, 22, 18))) ShowMenu(FillSelectMenu);
        else if (In(p, new Rectangle(101, by, 22, 18))) ShowMenu(FillMiscMenu);
        else if (In(p, new Rectangle(LW - 46, by, 22, 18))) ShowMenu(App.FillListMenu);
        else BeginMove();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_resizing)
        {
            var c = Cursor.Position;
            int w = Snap(_resizeStartSize.Width + (c.X - _resizeStart.X) / S, MinW, 25);
            int h = Snap(_resizeStartSize.Height + (c.Y - _resizeStart.Y) / S, MinH, 29);
            if (w != LW || h != LH)
            {
                SetLogicalSize(w, h);
                App.S.PlW = w; App.S.PlH = h;
                ClampScroll();
            }
        }
        else if (_dragScroll) ScrollTo(ToL(e.Location).Y);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_closePressed)
        {
            _closePressed = false;
            if (In(ToL(e.Location), CloseRect)) App.TogglePl();
            Invalidate();
        }
        _resizing = false;
        if (_dragScroll) { _dragScroll = false; Invalidate(); }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _scroll -= Math.Sign(e.Delta) * 3;
        ClampScroll();
        Invalidate();
    }

    void ScrollTo(int y)
    {
        int travel = ListH - 18;
        float f = Math.Clamp((y - ListY - 9) / (float)Math.Max(1, travel), 0, 1);
        _scroll = (int)Math.Round(f * MaxScroll);
        Invalidate();
    }

    void SelectOnly(int i)
    {
        foreach (var it in Pl.Items) it.Selected = false;
        if (i >= 0 && i < Pl.Count) Pl.Items[i].Selected = true;
        _anchor = _focus = i;
    }

    void ClickRow(int i, bool dbl)
    {
        if (i >= Pl.Count) { SelectOnly(-1); Invalidate(); return; }
        if (dbl) { SelectOnly(i); App.PlayIndex(i); Invalidate(); return; }
        var mods = ModifierKeys;
        if ((mods & Keys.Shift) != 0 && _anchor >= 0)
        {
            int a = Math.Min(_anchor, i), b = Math.Max(_anchor, i);
            if ((mods & Keys.Control) == 0) foreach (var it in Pl.Items) it.Selected = false;
            for (int k = a; k <= b; k++) Pl.Items[k].Selected = true;
            _focus = i;
        }
        else if ((mods & Keys.Control) != 0)
        {
            Pl.Items[i].Selected = !Pl.Items[i].Selected;
            _anchor = _focus = i;
        }
        else SelectOnly(i);
        Invalidate();
    }

    // ---------------------------------------------------------------- keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int n = Pl.Count;
        switch (e.KeyCode)
        {
            case Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End when n > 0 && !e.Alt:
            {
                int f = _focus < 0 ? 0 : _focus;
                f = e.KeyCode switch
                {
                    Keys.Up => f - 1, Keys.Down => f + 1,
                    Keys.PageUp => f - VisibleRows, Keys.PageDown => f + VisibleRows,
                    Keys.Home => 0, _ => n - 1,
                };
                f = Math.Clamp(f, 0, n - 1);
                if (e.Shift && _anchor >= 0)
                {
                    foreach (var it in Pl.Items) it.Selected = false;
                    for (int k = Math.Min(_anchor, f); k <= Math.Max(_anchor, f); k++) Pl.Items[k].Selected = true;
                    _focus = f;
                }
                else SelectOnly(f);
                EnsureVisible(f);
                e.Handled = true;
                break;
            }
            case Keys.Enter when _focus >= 0 && _focus < n:
                App.PlayIndex(_focus); e.Handled = true; break;
            case Keys.Delete:
                Pl.RemoveSelected(); _focus = Math.Min(_focus, Pl.Count - 1); e.Handled = true; break;
            case Keys.A when e.Control:
                Pl.SelectAll(true); e.Handled = true; break;
        }
        if (e.Handled) { e.SuppressKeyPress = true; Invalidate(); return; }
        base.OnKeyDown(e);
    }

    // ---------------------------------------------------------------- menus

    void ShowMenu(Action<ToolStripItemCollection> fill)
    {
        var m = new ContextMenuStrip();
        fill(m.Items);
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(Cursor.Position);
    }

    void ShowListMenu() => ShowMenu(items =>
    {
        items.Add("Play", null, (_, _) => { if (_focus >= 0) App.PlayIndex(_focus); });
        items.Add("Remove", null, (_, _) => Pl.RemoveSelected());
        items.Add("Crop", null, (_, _) => Pl.Crop());
        items.Add(new ToolStripSeparator());
        items.Add("Show in folder", null, (_, _) => App.ShowInFolder(_focus));
    });

    void FillRemoveMenu(ToolStripItemCollection items)
    {
        items.Add("Remove selected", null, (_, _) => Pl.RemoveSelected());
        items.Add("Crop selection", null, (_, _) => Pl.Crop());
        items.Add("Remove missing files", null, (_, _) => App.RemoveMissing());
        items.Add("Clear playlist", null, (_, _) => Pl.Clear());
    }

    void FillSelectMenu(ToolStripItemCollection items)
    {
        items.Add("Select all", null, (_, _) => Pl.SelectAll(true));
        items.Add("Select none", null, (_, _) => Pl.SelectAll(false));
        items.Add("Invert selection", null, (_, _) => Pl.InvertSelection());
    }

    void FillMiscMenu(ToolStripItemCollection items)
    {
        items.Add("Sort by title", null, (_, _) => Pl.Sort((a, b) => string.Compare(a.Display, b.Display, StringComparison.OrdinalIgnoreCase)));
        items.Add("Sort by file name", null, (_, _) => Pl.Sort((a, b) => string.Compare(Path.GetFileName(a.Path), Path.GetFileName(b.Path), StringComparison.OrdinalIgnoreCase)));
        items.Add("Sort by path", null, (_, _) => Pl.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase)));
        items.Add(new ToolStripSeparator());
        items.Add("Reverse", null, (_, _) => Pl.Reverse());
        items.Add("Randomize", null, (_, _) => Pl.Randomize());
    }

    protected override void OnFilesDropped(string[] files, Point client)
    {
        var p = ToL(client);
        int at = p.Y >= ListY && p.Y < ListY + ListH ? Math.Min(RowAt(p), Pl.Count) : -1;
        App.AddPaths(files, replace: false, play: false, insertAt: at);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; App.TogglePl(); }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _font?.Dispose();
        base.Dispose(disposing);
    }
}
