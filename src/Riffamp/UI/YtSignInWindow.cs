using Microsoft.Web.WebView2.WinForms;
using Riffamp.Core.YouTube;

namespace Riffamp.UI;

/// <summary>
/// Sign in to YouTube Music: Google's own sign-in page in Windows' Edge WebView2. When it lands on
/// YouTube Music signed in, Riffamp keeps that sign-in (see <see cref="YtAccount"/>) and the window
/// closes; the engine closes with it.
/// </summary>
public sealed class YtSignInWindow : Form
{
    const string Start = "https://accounts.google.com/ServiceLogin?service=youtube&passive=true&continue=" +
        "https%3A%2F%2Fwww.youtube.com%2Fsignin%3Faction_handle_signin%3Dtrue%26app%3Ddesktop%26next%3Dhttps%253A%252F%252Fmusic.youtube.com%252F";

    readonly App _app;
    readonly bool _fresh;
    WebView2? _web;
    bool _done;

    public YtSignInWindow(App app, bool fresh)
    {
        _app = app;
        _fresh = fresh;
        Text = "Riffamp - Sign in to YouTube Music";
        Icon = app.Main.Icon;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(520 * DeviceDpi / 96, 680 * DeviceDpi / 96);
        BackColor = Color.White;
        Shown += async (_, _) => await Open();
    }

    async Task Open()
    {
        try
        {
            var env = await WebEnv.Get();
            _web = new WebView2 { Dock = DockStyle.Fill };
            Controls.Add(_web);
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            if (_fresh) core.CookieManager.DeleteAllCookies();   // signed out before: no old sign-in comes back
            // links that want a new window open here
            core.NewWindowRequested += (_, e) => { e.Handled = true; core.Navigate(e.Uri); };
            core.SourceChanged += (_, _) => Text = $"Riffamp - Sign in to YouTube Music ({HostOf(core.Source)})";
            core.NavigationCompleted += async (_, _) => await Check();
            core.Navigate(Start);
        }
        catch (Exception ex)
        {
            App.LogError("sign-in: " + ex);
            WebEnv.Reset();
            MessageBox.Show(this, "The sign-in page could not open: " + ex.Message +
                "\n\nIt needs Microsoft Edge WebView2, which is part of Windows 11 (or get it from microsoft.com/edge/webview2).",
                "Sign in to YouTube Music", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close();
        }
    }

    static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "loading";

    /// <summary>On YouTube Music with a sign-in: keep it and close.</summary>
    async Task Check()
    {
        if (_done || _web?.CoreWebView2 is not { } core) return;
        if (!core.Source.StartsWith("https://music.youtube.com", StringComparison.OrdinalIgnoreCase)) return;
        var cookies = await core.CookieManager.GetCookiesAsync("https://music.youtube.com");
        if (!YtAccount.Take(cookies.Select(c => c.ToSystemNetCookie()))) return;
        _done = true;
        _app.S.YtForget = false;
        try { YtAccount.SetName(await YtMusic.AccountName(CancellationToken.None)); } catch { }
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _web?.Dispose();
        base.Dispose(disposing);
    }
}
