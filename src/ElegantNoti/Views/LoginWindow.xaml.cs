using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ElegantNoti.Helpers;
using ElegantNoti.Services;
using Microsoft.Web.WebView2.Core;

namespace ElegantNoti.Views;

/// <summary>
/// Embedded Edge window where the user logs into the company site themselves (SSO/MFA work as usual).
/// Only the JSESSIONID + INITSESSIONID cookies are taken from it; the password is never seen.
/// </summary>
public partial class LoginWindow : Window
{
    private const string RuntimeDownloadUrl = "https://developer.microsoft.com/microsoft-edge/webview2/";

    private readonly CompanySessionService _session;
    private readonly Uri _site;
    private bool _ready;
    private bool _refreshing;
    private DispatcherTimer? _poll;

    /// <summary>True when the window closed because a session was saved.</summary>
    public bool Saved { get; private set; }

    public LoginWindow(CompanySessionService session, Uri site)
    {
        InitializeComponent();
        _session = session;
        _site = site;
        UrlBox.Text = site.AbsoluteUri;
        Loaded += async (_, _) => await InitializeBrowserAsync();
        Closed += (_, _) =>
        {
            _poll?.Stop();
            _ready = false;
            Web.Dispose(); // shut the browser processes down right away
        };
    }

    private async Task InitializeBrowserAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebViewDataDir);
            await Web.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            Log.Write(ex, "Login.WebView2Runtime");
            StatusText.Text = $"Máy chưa có Microsoft Edge WebView2 Runtime. Tải tại: {RuntimeDownloadUrl}";
            return;
        }
        catch (Exception ex)
        {
            Log.Write(ex, "Login.WebView2Init");
            StatusText.Text = $"Không khởi tạo được trình duyệt: {ex.Message}";
            return;
        }

        _ready = true;
        SaveButton.IsEnabled = true; // always clickable: Save re-reads the cookies itself
        var core = Web.CoreWebView2;
        core.SourceChanged += async (_, _) =>
        {
            UrlBox.Text = core.Source;
            await RefreshCookieStateAsync();
        };
        core.NavigationCompleted += async (_, _) => await RefreshCookieStateAsync();
        core.Navigate(_site.AbsoluteUri);
        StatusText.Text = "Hãy đăng nhập như bình thường. Khi đủ cookie phiên, cửa sổ sẽ tự lưu và đóng.";

        // SPA logins set cookies via XHR without a navigation, so also poll while the window is open.
        _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _poll.Tick += async (_, _) => await RefreshCookieStateAsync();
        _poll.Start();
    }

    /// <summary>Picks the session cookies, preferring ones whose domain matches the company site.</summary>
    private async Task<(Dictionary<string, CoreWebView2Cookie> Found, List<CoreWebView2Cookie> All)> ReadSessionCookiesAsync()
    {
        // Empty URI = every cookie in this private profile; the site and current page URLs are
        // queried too in case a runtime version only returns URL-matched cookies.
        var manager = Web.CoreWebView2.CookieManager;
        var all = new List<CoreWebView2Cookie>();
        foreach (var uri in new[] { "", _site.AbsoluteUri, Web.CoreWebView2.Source }.Distinct())
        {
            try
            {
                all.AddRange(await manager.GetCookiesAsync(uri));
            }
            catch (ArgumentException)
            {
                // Some runtimes reject an empty URI; the URL-scoped queries still run.
            }
        }
        var host = _site.Host;
        var found = new Dictionary<string, CoreWebView2Cookie>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in CompanySessionService.RequiredCookies)
        {
            var match = all
                .Where(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && c.Value.Length > 0)
                .OrderByDescending(c => DomainMatches(c.Domain, host))
                .ThenByDescending(c => c.Path.Length)
                .FirstOrDefault();
            if (match != null) found[name] = match;
        }
        return (found, all);
    }

    /// <summary>Cookie names (never values) seen in the profile, to diagnose a missing session cookie.</summary>
    private static string DescribeNames(IEnumerable<CoreWebView2Cookie> all)
    {
        var names = all.Select(c => $"{c.Name} ({c.Domain}{c.Path})").Distinct().ToList();
        return names.Count == 0 ? "không có cookie nào" : string.Join(", ", names);
    }

    private static bool DomainMatches(string cookieDomain, string host)
    {
        var d = cookieDomain.TrimStart('.');
        return host.Equals(d, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase);
    }

    private async Task RefreshCookieStateAsync()
    {
        if (!_ready || _refreshing) return;
        _refreshing = true;
        try
        {
            var (found, _) = await ReadSessionCookiesAsync();
            if (!_ready) return;
            var missing = CompanySessionService.RequiredCookies.Where(n => !found.ContainsKey(n)).ToList();
            if (missing.Count == 0)
            {
                // Both cookies present: save and close the browser without waiting for a click.
                SaveAndClose(found);
                return;
            }
            StatusText.Text = $"Đang chờ đăng nhập... (chưa thấy cookie: {string.Join(", ", missing)})";
        }
        catch (Exception ex)
        {
            Log.Write(ex, "Login.ReadCookies");
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        try
        {
            var (found, all) = await ReadSessionCookiesAsync();
            var missing = CompanySessionService.RequiredCookies.Where(n => !found.ContainsKey(n)).ToList();
            if (missing.Count > 0)
            {
                var seen = DescribeNames(all);
                Log.Write($"Login save: missing {string.Join(", ", missing)}; cookies seen: {seen}");
                StatusText.Text = $"Chưa thấy cookie {string.Join(", ", missing)}. Cookie đang có: {seen}";
                return;
            }

            SaveAndClose(found);
        }
        catch (Exception ex)
        {
            Log.Write(ex, "Login.Save");
            StatusText.Text = $"Không lưu được phiên: {ex.Message}";
        }
    }

    /// <summary>Persists both session cookies, then closes the window (which disposes WebView2).</summary>
    private void SaveAndClose(Dictionary<string, CoreWebView2Cookie> found)
    {
        if (!_ready) return; // already saved / closing
        _ready = false;
        _poll?.Stop();

        var j = found[CompanySessionService.JsessionidName];
        var i = found[CompanySessionService.InitSessionIdName];
        var now = DateTimeOffset.Now;
        try
        {
            _session.Save(new SessionData
            {
                Jsessionid = j.Value,
                InitSessionId = i.Value,
                JsessionidExpires = ExpiryOf(j),
                InitSessionIdExpires = ExpiryOf(i),
                SavedAt = now,
                UpdatedAt = now,
            });
        }
        catch (Exception ex)
        {
            Log.Write(ex, "Login.Save");
            StatusText.Text = $"Không lưu được phiên: {ex.Message}";
            _ready = true;
            _poll?.Start();
            return;
        }
        Log.Write("Company session saved");
        Saved = true;
        Close();
    }

    private static DateTimeOffset? ExpiryOf(CoreWebView2Cookie c) =>
        c.IsSession ? null : new DateTimeOffset(c.Expires.ToUniversalTime(), TimeSpan.Zero);
}
