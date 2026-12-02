using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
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

    public LoginWindow(CompanySessionService session, Uri site)
    {
        InitializeComponent();
        _session = session;
        _site = site;
        UrlBox.Text = site.AbsoluteUri;
        Loaded += async (_, _) => await InitializeBrowserAsync();
        Closed += (_, _) => Web.Dispose(); // shut the browser processes down right away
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
        var core = Web.CoreWebView2;
        core.SourceChanged += (_, _) => UrlBox.Text = core.Source;
        core.NavigationCompleted += async (_, _) => await RefreshCookieStateAsync();
        core.Navigate(_site.AbsoluteUri);
        StatusText.Text = "Hãy đăng nhập như bình thường, sau đó bấm \"Lưu phiên đăng nhập\".";
    }

    /// <summary>Picks the session cookies, preferring ones whose domain matches the company site.</summary>
    private async Task<Dictionary<string, CoreWebView2Cookie>> ReadSessionCookiesAsync()
    {
        // Empty URI = every cookie in this private profile, so a cookie scoped to a sub-path is not missed.
        var all = await Web.CoreWebView2.CookieManager.GetCookiesAsync("");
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
        return found;
    }

    private static bool DomainMatches(string cookieDomain, string host)
    {
        var d = cookieDomain.TrimStart('.');
        return host.Equals(d, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase);
    }

    private async Task RefreshCookieStateAsync()
    {
        if (!_ready) return;
        try
        {
            var found = await ReadSessionCookiesAsync();
            var missing = CompanySessionService.RequiredCookies.Where(n => !found.ContainsKey(n)).ToList();
            SaveButton.IsEnabled = missing.Count == 0;
            StatusText.Text = missing.Count == 0
                ? "Đã thấy đủ cookie phiên. Bấm \"Lưu phiên đăng nhập\" khi đăng nhập xong."
                : $"Đang chờ đăng nhập... (chưa thấy cookie: {string.Join(", ", missing)})";
        }
        catch (Exception ex)
        {
            Log.Write(ex, "Login.ReadCookies");
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        try
        {
            var found = await ReadSessionCookiesAsync();
            var missing = CompanySessionService.RequiredCookies.Where(n => !found.ContainsKey(n)).ToList();
            if (missing.Count > 0)
            {
                StatusText.Text = $"Chưa thấy cookie {string.Join(", ", missing)}, hãy hoàn tất đăng nhập.";
                SaveButton.IsEnabled = false;
                return;
            }

            var j = found[CompanySessionService.JsessionidName];
            var i = found[CompanySessionService.InitSessionIdName];
            var now = DateTimeOffset.Now;
            _session.Save(new SessionData
            {
                Jsessionid = j.Value,
                InitSessionId = i.Value,
                JsessionidExpires = ExpiryOf(j),
                InitSessionIdExpires = ExpiryOf(i),
                SavedAt = now,
                UpdatedAt = now,
            });
            Log.Write("Company session saved");
            Close();
        }
        catch (Exception ex)
        {
            Log.Write(ex, "Login.Save");
            StatusText.Text = $"Không lưu được phiên: {ex.Message}";
        }
    }

    private static DateTimeOffset? ExpiryOf(CoreWebView2Cookie c) =>
        c.IsSession ? null : new DateTimeOffset(c.Expires.ToUniversalTime(), TimeSpan.Zero);
}
