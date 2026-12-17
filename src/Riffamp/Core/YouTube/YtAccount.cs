using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Riffamp.Core.YouTube;

/// <summary>
/// The YouTube Music sign-in: the cookies Google gave the sign-in window, kept encrypted for this
/// Windows user only (DPAPI) in youtube-signin.dat, and sent with Riffamp's YouTube Music requests,
/// signed the way the website signs them. Nothing else is stored; signing out deletes the file.
/// </summary>
public static class YtAccount
{
    const string Origin = "https://music.youtube.com";
    static readonly Uri OriginUri = new(Origin);
    static readonly byte[] Entropy = "Riffamp YouTube Music sign-in"u8.ToArray();
    // (saved under an earlier name, Newamp or Rinamp: read once, saved again)
    static readonly byte[][] OldEntropy = { "Newamp YouTube Music sign-in"u8.ToArray(), "Rinamp YouTube Music sign-in"u8.ToArray() };
    static byte[]? Unprotect(byte[] raw, byte[] entropy)
    {
        try { return ProtectedData.Unprotect(raw, entropy, DataProtectionScope.CurrentUser); }
        catch (CryptographicException) { return null; }
    }

    static string FilePath => Path.Combine(AppPaths.DataDir, "youtube-signin.dat");

    static CookieContainer? _jar;
    static readonly object Lock = new();

    public static bool SignedIn => _jar != null;
    public static string Name { get; private set; } = "";

    /// <summary>Signed in or out (on the thread that did it).</summary>
    public static event Action? Changed;

    sealed record Saved(string Name, List<SavedCookie> Cookies);
    sealed record SavedCookie(string Name, string Value, string Domain, string Path, DateTime Expires, bool Secure, bool HttpOnly);

    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var raw = File.ReadAllBytes(FilePath);
            byte[]? json;
            bool old = false;
            json = Unprotect(raw, Entropy);
            for (int i = 0; json == null && i < OldEntropy.Length; i++) { json = Unprotect(raw, OldEntropy[i]); old = json != null; }
            if (json == null) throw new CryptographicException("the sign-in file can't be read");
            var s = JsonSerializer.Deserialize<Saved>(json);
            if (s == null || s.Cookies.Count == 0) return;
            var jar = new CookieContainer();
            foreach (var c in s.Cookies)
                if (c.Expires == DateTime.MinValue || c.Expires > DateTime.UtcNow)
                    jar.Add(new Cookie(c.Name, c.Value, c.Path, c.Domain) { Expires = c.Expires, Secure = c.Secure, HttpOnly = c.HttpOnly });
            _jar = jar;
            Name = s.Name;
            if (old) Save();
        }
        catch { _jar = null; }
    }

    static void Save()
    {
        try
        {
            Saved s;
            lock (Lock)
            {
                if (_jar == null) return;
                s = new Saved(Name, _jar.GetAllCookies().Select(c => new SavedCookie(c.Name, c.Value, c.Domain, c.Path, c.Expires, c.Secure, c.HttpOnly)).ToList());
            }
            var data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(s), Entropy, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(AppPaths.DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, FilePath, true);
        }
        catch { }
    }

    /// <summary>The sign-in window got these cookies: keeps the YouTube ones if they carry a sign-in.</summary>
    public static bool Take(IEnumerable<Cookie> cookies)
    {
        var jar = new CookieContainer();
        foreach (var c in cookies)
            if (c.Domain.TrimStart('.').EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase))
                try { jar.Add(c); } catch { }
        if (SapiSid(jar) == null) return false;
        lock (Lock) { _jar = jar; Name = ""; }
        Save();
        Changed?.Invoke();
        return true;
    }

    public static void SetName(string name)
    {
        if (name == Name || _jar == null) return;
        Name = name;
        Save();
        Changed?.Invoke();
    }

    public static void SignOut()
    {
        lock (Lock) { _jar = null; Name = ""; }
        try { File.Delete(FilePath); } catch { }
        Changed?.Invoke();
    }

    static string? SapiSid(CookieContainer jar)
    {
        var c = jar.GetCookies(OriginUri);
        return c["SAPISID"]?.Value ?? c["__Secure-3PAPISID"]?.Value;
    }

    /// <summary>Adds the sign-in to a YouTube Music request (nothing when signed out).</summary>
    internal static void Sign(HttpRequestMessage req)
    {
        string? sid, cookies;
        lock (Lock)
        {
            if (_jar == null) return;
            sid = SapiSid(_jar);
            cookies = _jar.GetCookieHeader(OriginUri);
        }
        if (sid == null) return;
        long ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var hash = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes($"{ts} {sid} {Origin}")));
        req.Headers.TryAddWithoutValidation("Authorization", $"SAPISIDHASH {ts}_{hash}");
        req.Headers.TryAddWithoutValidation("Cookie", cookies);
        req.Headers.TryAddWithoutValidation("X-Goog-AuthUser", "0");
        req.Headers.TryAddWithoutValidation("X-Origin", Origin);
    }

    /// <summary>Google renews some sign-in cookies in its answers: they are kept.</summary>
    internal static void Renew(HttpResponseMessage r)
    {
        if (_jar == null || !r.Headers.TryGetValues("Set-Cookie", out var set)) return;
        bool any = false;
        lock (Lock)
        {
            if (_jar == null) return;
            foreach (var h in set)
                try { _jar.SetCookies(OriginUri, h); any = true; } catch { }
        }
        if (any) Save();
    }
}
