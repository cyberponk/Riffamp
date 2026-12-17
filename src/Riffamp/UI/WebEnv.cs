using Microsoft.Web.WebView2.Core;
using Riffamp.Core;

namespace Riffamp.UI;

/// <summary>
/// The one Edge WebView2 profile Riffamp uses (in its data folder): the video views and the YouTube
/// Music sign-in window share it, with switches that keep its processes few and quiet.
/// </summary>
static class WebEnv
{
    static Task<CoreWebView2Environment>? _env;

    public static Task<CoreWebView2Environment> Get()
    {
        // black from the very first frame: no white flash while a view starts
        Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "FF000000");
        return _env ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.DataDir, "WebView2"),
            new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required --renderer-process-limit=1 --disable-background-networking " +
                "--disable-component-update --disable-extensions --disable-sync --disable-features=Translate,msSmartScreenProtection,msEdgeShoppingAssistant,SpareRendererForSitePerProcess"));
    }

    /// <summary>After a failure (no WebView2 yet), the next Get tries again.</summary>
    public static void Reset() => _env = null;
}
