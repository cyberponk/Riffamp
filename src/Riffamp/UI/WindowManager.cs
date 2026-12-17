namespace Riffamp.UI;

/// <summary>
/// Moves the windows: they snap to each other and to the screen edges, and windows docked to the
/// main window move with it.
/// </summary>
public sealed class WindowManager
{
    /// <summary>How close windows pull together, in pixels; 0 = no snapping.</summary>
    public int SnapDistance { get; set; } = 10;
    readonly List<SkinForm> _windows = new();
    SkinForm? _main;
    Point _startCursor, _startLoc;
    readonly List<(SkinForm form, Point loc)> _group = new();

    public void Register(SkinForm f, bool isMain = false)
    {
        _windows.Add(f);
        if (isMain) _main = f;
    }

    public IReadOnlyList<SkinForm> Windows => _windows;

    public void BeginDrag(SkinForm f)
    {
        _startCursor = Cursor.Position;
        _startLoc = f.Location;
        _group.Clear();
        if (f == _main)
            foreach (var w in Docked(f)) _group.Add((w, w.Location));
    }

    public void EndDrag() => _group.Clear();

    public void DragTo(SkinForm f)
    {
        var c = Cursor.Position;
        var want = new Rectangle(_startLoc.X + c.X - _startCursor.X, _startLoc.Y + c.Y - _startCursor.Y, f.Width, f.Height);
        var r = Snap(want, f);
        f.Location = r.Location;
        int dx = r.X - _startLoc.X, dy = r.Y - _startLoc.Y;
        foreach (var (w, l) in _group) w.Location = new Point(l.X + dx, l.Y + dy);
    }

    Rectangle _resStart;
    readonly List<(SkinForm form, Point loc)> _resGroup = new();

    /// <summary>A window starts zooming: the windows docked below it or to its right will follow its edges.</summary>
    public void BeginResize(SkinForm f)
    {
        _resStart = f.Bounds;
        _resGroup.Clear();
        foreach (var w in Docked(f)) _resGroup.Add((w, w.Location));
    }

    public void ResizeTo(SkinForm f)
    {
        if (_resGroup.Count == 0) return;
        var b = f.Bounds;
        int dx = b.Right - _resStart.Right, dy = b.Bottom - _resStart.Bottom;
        foreach (var (w, l) in _resGroup)
            w.Location = new Point(l.X >= _resStart.Right - 1 ? l.X + dx : l.X, l.Y >= _resStart.Bottom - 1 ? l.Y + dy : l.Y);
    }

    public void EndResize() => _resGroup.Clear();

    /// <summary>
    /// A window's right edge (<paramref name="x"/>) or bottom edge being dragged to <paramref name="edge"/>:
    /// pulled to another window's edge or the screen's when within the snap distance.
    /// </summary>
    public int SnapEdge(SkinForm f, bool x, int edge, Rectangle r)
    {
        if (SnapDistance <= 0) return edge;
        int best = SnapDistance + 1, result = edge;
        void Try(int t) { if (Math.Abs(t - edge) < Math.Abs(best)) { best = t - edge; result = t; } }
        foreach (var w in _windows)
        {
            if (w == f || !w.Visible || _resGroup.Any(g => g.form == w)) continue;
            var t = w.Bounds;
            if (x) { if (r.Top <= t.Bottom + SnapDistance && r.Bottom >= t.Top - SnapDistance) { Try(t.Left); Try(t.Right); } }
            else if (r.Left <= t.Right + SnapDistance && r.Right >= t.Left - SnapDistance) { Try(t.Top); Try(t.Bottom); }
        }
        var wa = Screen.FromRectangle(r).WorkingArea;
        Try(x ? wa.Right : wa.Bottom);
        return Math.Abs(best) <= SnapDistance ? result : edge;
    }

    /// <summary>Every visible window touching <paramref name="root"/>, directly or through another.</summary>
    public List<SkinForm> Docked(SkinForm root)
    {
        var set = new List<SkinForm> { root };
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var w in _windows)
            {
                if (!w.Visible || set.Contains(w)) continue;
                if (set.Any(s => Touches(s.Bounds, w.Bounds))) { set.Add(w); grew = true; }
            }
        }
        set.Remove(root);
        return set;
    }

    static bool Touches(Rectangle a, Rectangle b) =>
        ((a.Right == b.Left || a.Left == b.Right) && a.Top < b.Bottom && b.Top < a.Bottom) ||
        ((a.Bottom == b.Top || a.Top == b.Bottom) && a.Left < b.Right && b.Left < a.Right);

    Rectangle Snap(Rectangle r, SkinForm f)
    {
        if (SnapDistance <= 0) return r;
        int bestX = SnapDistance + 1, bestY = SnapDistance + 1, dx = 0, dy = 0;
        void TryX(int d) { if (Math.Abs(d) < Math.Abs(bestX)) { bestX = d; dx = d; } }
        void TryY(int d) { if (Math.Abs(d) < Math.Abs(bestY)) { bestY = d; dy = d; } }

        foreach (var w in _windows)
        {
            if (w == f || !w.Visible || _group.Any(g => g.form == w)) continue;
            var t = w.Bounds;
            bool vertNear = r.Top <= t.Bottom + SnapDistance && r.Bottom >= t.Top - SnapDistance;
            bool horzNear = r.Left <= t.Right + SnapDistance && r.Right >= t.Left - SnapDistance;
            if (vertNear)
            {
                TryX(t.Right - r.Left); TryX(t.Left - r.Right);
                TryX(t.Left - r.Left); TryX(t.Right - r.Right);
            }
            if (horzNear)
            {
                TryY(t.Bottom - r.Top); TryY(t.Top - r.Bottom);
                TryY(t.Top - r.Top); TryY(t.Bottom - r.Bottom);
            }
        }
        var wa = Screen.FromRectangle(r).WorkingArea;
        TryX(wa.Left - r.Left); TryX(wa.Right - r.Right);
        TryY(wa.Top - r.Top); TryY(wa.Bottom - r.Bottom);

        if (Math.Abs(bestX) <= SnapDistance) r.X += dx;
        if (Math.Abs(bestY) <= SnapDistance) r.Y += dy;
        return r;
    }

    /// <summary>After a scale change: every window keeps its place relative to the main window.</summary>
    public void Rescale(int oldScale, int newScale)
    {
        if (_main == null) return;
        var origin = _main.Location;
        foreach (var w in _windows)
        {
            if (w != _main)
            {
                var rel = new Point(w.Left - origin.X, w.Top - origin.Y);
                w.Location = new Point(origin.X + rel.X * newScale / oldScale, origin.Y + rel.Y * newScale / oldScale);
            }
            w.Rescale();
        }
    }
}
