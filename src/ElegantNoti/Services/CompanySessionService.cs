using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ElegantNoti.Helpers;
using ElegantNoti.Models;

namespace ElegantNoti.Services;

/// <summary>The two company-site cookies that make up a logged-in session.</summary>
public sealed record SessionData
{
    public string Jsessionid { get; init; } = "";
    public string InitSessionId { get; init; } = "";

    /// <summary>Null = browser-session cookie (lives until the server drops it).</summary>
    public DateTimeOffset? JsessionidExpires { get; init; }
    public DateTimeOffset? InitSessionIdExpires { get; init; }

    public DateTimeOffset SavedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>Set when the server deleted a cookie or rejected the session.</summary>
    public bool Expired { get; init; }

    [JsonIgnore]
    public bool IsComplete => Jsessionid.Length > 0 && InitSessionId.Length > 0;

    /// <summary>Earliest expiry of the two cookies, if either has one.</summary>
    [JsonIgnore]
    public DateTimeOffset? Expires =>
        JsessionidExpires is { } a && InitSessionIdExpires is { } b ? (a < b ? a : b)
        : JsessionidExpires ?? InitSessionIdExpires;
}

/// <summary>Result of the last check-login call (Unknown until one has run).</summary>
public enum LoginState { Unknown, Checking, LoggedIn, Expired, NotLoggedIn, Error }

/// <summary>
/// Stores the company-site session (JSESSIONID + INITSESSIONID) encrypted with DPAPI,
/// and hands out HttpClients that always send both cookies and keep them up to date
/// from the server's Set-Cookie headers.
/// </summary>
public sealed class CompanySessionService
{
    public const string JsessionidName = "JSESSIONID";
    public const string InitSessionIdName = "INITSESSIONID";
    public static readonly string[] RequiredCookies = { JsessionidName, InitSessionIdName };

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ElegantNoti.CompanySession.v1");

    private readonly object _gate = new();
    private SessionData? _current;

    /// <summary>Set by App (PresenceService): false while the PC is locked, the display is off or it sleeps.</summary>
    public Func<bool>? AutomaticCallsAllowed { get; set; }

    /// <summary>Background/automatic company API calls must check this; user-initiated ones need not.</summary>
    public bool CanRunAutomatic => AutomaticCallsAllowed?.Invoke() ?? true;

    /// <summary>Serializes company HTTP requests (see SessionCookieHandler).</summary>
    internal SemaphoreSlim RequestGate { get; } = new(1, 1);

    /// <summary>Raised after the session is saved, updated or cleared (may be on a background thread).</summary>
    public event Action? SessionChanged;

    public CompanySessionService()
    {
        _current = Load();
    }

    public SessionData? Current
    {
        get { lock (_gate) return _current; }
    }

    /// <summary>Outcome of the last check-login call.</summary>
    public LoginState State { get; private set; }

    /// <summary>Employee returned by check-login; memory only.</summary>
    public EmployeeInfo? CurrentEmployee { get; private set; }

    /// <summary>Both cookies present, not deleted by the server and not past their expiry.</summary>
    public bool HasSession
    {
        get
        {
            var s = Current;
            return s is { IsComplete: true, Expired: false } && !(s.Expires < DateTimeOffset.Now);
        }
    }

    public void Save(SessionData data)
    {
        lock (_gate)
        {
            Persist(data);
            _current = data;
            State = LoginState.Unknown; // fresh login: not verified by check-login yet
        }
        SessionChanged?.Invoke();
    }

    /// <summary>Logout: forgets the cookies and the login browser profile.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _current = null;
            State = LoginState.NotLoggedIn;
            CurrentEmployee = null;
            try
            {
                if (File.Exists(AppPaths.SessionPath)) File.Delete(AppPaths.SessionPath);
            }
            catch (Exception ex)
            {
                Log.Write(ex, "Session.Clear");
            }
        }

        try
        {
            if (Directory.Exists(AppPaths.WebViewDataDir)) Directory.Delete(AppPaths.WebViewDataDir, true);
        }
        catch (Exception ex)
        {
            // Browser processes may still hold files for a moment after the login window closes.
            Log.Write(ex, "Session.ClearWebView");
        }
        SessionChanged?.Invoke();
    }

    /// <summary>Value for the Cookie request header, or null when there is no complete session.</summary>
    public string? CookieHeader()
    {
        var s = Current;
        return s is { IsComplete: true }
            ? $"{JsessionidName}={s.Jsessionid}; {InitSessionIdName}={s.InitSessionId}"
            : null;
    }

    /// <summary>Overwrites JSESSIONID / INITSESSIONID from Set-Cookie response headers; other cookies are ignored.</summary>
    public void ApplySetCookie(IEnumerable<string> headers)
    {
        bool changed = false;
        lock (_gate)
        {
            if (_current == null) return;
            var s = _current;
            foreach (var header in headers)
            {
                if (!TryParseSetCookie(header, out var name, out var value, out var expires, out var deleted)) continue;

                bool isJ = name.Equals(JsessionidName, StringComparison.OrdinalIgnoreCase);
                bool isI = name.Equals(InitSessionIdName, StringComparison.OrdinalIgnoreCase);
                if (!isJ && !isI) continue;

                if (deleted)
                {
                    s = s with { Expired = true };
                    Log.Write($"Session cookie deleted by server: {name}");
                }
                else if (isJ)
                {
                    s = s with { Jsessionid = value, JsessionidExpires = expires, Expired = false };
                    Log.Write($"Session cookie updated: {name}");
                }
                else
                {
                    s = s with { InitSessionId = value, InitSessionIdExpires = expires, Expired = false };
                    Log.Write($"Session cookie updated: {name}");
                }
                changed = true;
            }

            if (!changed) return;
            s = s with { UpdatedAt = DateTimeOffset.Now };
            try
            {
                Persist(s);
            }
            catch (Exception ex)
            {
                Log.Write(ex, "Session.Persist");
            }
            _current = s;
        }
        SessionChanged?.Invoke();
    }

    /// <summary>The server accepted the session again: drop a stale Expired flag.</summary>
    public void ClearExpired()
    {
        lock (_gate)
        {
            if (_current is not { Expired: true }) return;
            Log.Write("Company session valid again");
            _current = _current with { Expired = false, UpdatedAt = DateTimeOffset.Now };
            try
            {
                Persist(_current);
            }
            catch (Exception ex)
            {
                Log.Write(ex, "Session.Persist");
            }
        }
        SessionChanged?.Invoke();
    }

    /// <summary>Marks the session as rejected by the server (keeps the values for diagnostics).</summary>
    public void MarkExpired()
    {
        lock (_gate)
        {
            if (_current == null || _current.Expired) return;
            Log.Write("Company session marked expired");
            _current = _current with { Expired = true, UpdatedAt = DateTimeOffset.Now };
            try
            {
                Persist(_current);
            }
            catch (Exception ex)
            {
                Log.Write(ex, "Session.Persist");
            }
        }
        SessionChanged?.Invoke();
    }

    /// <summary>
    /// HttpClient that sends both session cookies on every request and saves cookie updates.
    /// Redirects are followed by the session handler itself so Set-Cookie on each hop is seen.
    /// </summary>
    public HttpClient CreateHttpClient(bool followRedirects = true)
    {
        var inner = new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false };
        return new HttpClient(new SessionCookieHandler(this, followRedirects) { InnerHandler = inner })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
    }

    private static readonly JsonSerializerOptions EmployeeJson = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Calls the check-login API with the saved cookies (redirects are not followed).
    /// 200 + employee JSON = logged in; 401/403/3xx or a non-JSON page = expired;
    /// network errors and other statuses leave the session untouched.
    /// </summary>
    public async Task<(LoginState State, string Detail)> CheckLoginAsync(Uri checkLoginUri)
    {
        if (Current is not { IsComplete: true })
        {
            SetState(LoginState.NotLoggedIn, null);
            return (LoginState.NotLoggedIn, "");
        }

        SetState(LoginState.Checking, CurrentEmployee);
        try
        {
            using var client = CreateHttpClient(followRedirects: false);
            using var request = new HttpRequestMessage(HttpMethod.Get, checkLoginUri);
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await client.SendAsync(request).ConfigureAwait(false);
            int code = (int)response.StatusCode;
            Log.Write($"Check-login: HTTP {code} {checkLoginUri.AbsolutePath}");

            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            if (code is 401 or 403 or (>= 300 and < 400))
            {
                ResponseDump.Write("check-login-failed", response, body);
                return Expire($"HTTP {code}");
            }

            if (!response.IsSuccessStatusCode)
            {
                ResponseDump.Write("check-login-failed", response, body);
                SetState(LoginState.Error, CurrentEmployee);
                return (LoginState.Error, $"HTTP {code}");
            }

            EmployeeInfo? employee = null;
            try
            {
                employee = JsonSerializer.Deserialize<EmployeeInfo>(body, EmployeeJson);
            }
            catch (JsonException)
            {
                // An HTML login page served with 200 means the session is gone.
            }
            if (employee is not { EmpNo.Length: > 0 })
            {
                // Only failed responses are dumped: a successful one holds personal data.
                ResponseDump.Write("check-login-failed", response, body);
                return Expire("không nhận được thông tin nhân viên");
            }

            ClearExpired(); // an earlier failed check may have flagged the session
            SetState(LoginState.LoggedIn, employee);
            return (LoginState.LoggedIn, $"HTTP {code}");
        }
        catch (Exception ex)
        {
            Log.Write(ex, "Session.CheckLogin");
            SetState(LoginState.Error, CurrentEmployee);
            return (LoginState.Error, ex.Message);
        }
    }

    private (LoginState, string) Expire(string detail)
    {
        Log.Write($"Check-login: session expired ({detail})");
        MarkExpired();
        SetState(LoginState.Expired, null);
        return (LoginState.Expired, detail);
    }

    private void SetState(LoginState state, EmployeeInfo? employee)
    {
        lock (_gate)
        {
            State = state;
            CurrentEmployee = employee;
        }
        SessionChanged?.Invoke();
    }

    private static void Persist(SessionData data)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(data);
        var encrypted = ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser);
        var tmp = AppPaths.SessionPath + ".tmp";
        File.WriteAllBytes(tmp, encrypted);
        File.Move(tmp, AppPaths.SessionPath, overwrite: true);
    }

    private static SessionData? Load()
    {
        try
        {
            if (!File.Exists(AppPaths.SessionPath)) return null;
            var json = ProtectedData.Unprotect(File.ReadAllBytes(AppPaths.SessionPath), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<SessionData>(json);
        }
        catch (Exception ex)
        {
            // Corrupt file or encrypted by another Windows user: treat as logged out.
            Log.Write(ex, "Session.Load");
            return null;
        }
    }

    private static readonly string[] CookieDateFormats =
    {
        "ddd, dd MMM yyyy HH:mm:ss 'GMT'",
        "ddd, dd-MMM-yyyy HH:mm:ss 'GMT'",
        "ddd, dd-MMM-yy HH:mm:ss 'GMT'",
        "dddd, dd-MMM-yy HH:mm:ss 'GMT'",
    };

    /// <summary>Minimal Set-Cookie parser: name, value, and expiry from Max-Age / Expires.</summary>
    internal static bool TryParseSetCookie(string header, out string name, out string value,
        out DateTimeOffset? expires, out bool deleted)
    {
        name = value = "";
        expires = null;
        deleted = false;

        var parts = header.Split(';');
        int eq = parts[0].IndexOf('=');
        if (eq <= 0) return false;
        name = parts[0][..eq].Trim();
        value = parts[0][(eq + 1)..].Trim();

        long? maxAge = null;
        for (int i = 1; i < parts.Length; i++)
        {
            var attr = parts[i];
            int aeq = attr.IndexOf('=');
            if (aeq <= 0) continue;
            var key = attr[..aeq].Trim();
            var val = attr[(aeq + 1)..].Trim();

            if (key.Equals("Max-Age", StringComparison.OrdinalIgnoreCase)
                && long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ma))
            {
                maxAge = ma;
            }
            else if (key.Equals("Expires", StringComparison.OrdinalIgnoreCase)
                && DateTimeOffset.TryParseExact(val, CookieDateFormats, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var exp))
            {
                expires = exp;
            }
        }

        // Max-Age wins over Expires (RFC 6265).
        if (maxAge is { } seconds) expires = seconds <= 0 ? DateTimeOffset.MinValue : DateTimeOffset.Now.AddSeconds(seconds);
        deleted = value.Length == 0 || expires < DateTimeOffset.Now;
        return true;
    }
}

/// <summary>
/// Attaches JSESSIONID + INITSESSIONID and X-Requested-With: XMLHttpRequest to every request,
/// and feeds Set-Cookie responses back
/// into <see cref="CompanySessionService"/>. Follows redirects itself (inner handler must not),
/// sending the cookies only while the redirect stays on the original host.
/// </summary>
public sealed class SessionCookieHandler : DelegatingHandler
{
    private const int MaxRedirects = 5;
    private const string AjaxHeader = "X-Requested-With";
    private const string AjaxValue = "XMLHttpRequest";

    private readonly CompanySessionService _session;
    private readonly bool _followRedirects;

    public SessionCookieHandler(CompanySessionService session, bool followRedirects)
    {
        _session = session;
        _followRedirects = followRedirects;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // One company request at a time: the server rotates JSESSIONID on responses, so parallel
        // requests carrying the same old cookie can leave the session inconsistent.
        await _session.RequestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await SendSerializedAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _session.RequestGate.Release();
        }
    }

    private async Task<HttpResponseMessage> SendSerializedAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var originalHost = request.RequestUri?.Host;
        var current = request;

        for (int hop = 0; ; hop++)
        {
            current.Headers.Remove("Cookie");
            bool sameHost = string.Equals(current.RequestUri?.Host, originalHost, StringComparison.OrdinalIgnoreCase);
            if (sameHost && _session.CookieHeader() is { } cookie)
                current.Headers.TryAddWithoutValidation("Cookie", cookie);

            // The company APIs answer AJAX-style requests only (empty body otherwise).
            if (!current.Headers.Contains(AjaxHeader))
                current.Headers.TryAddWithoutValidation(AjaxHeader, AjaxValue);

            var response = await base.SendAsync(current, cancellationToken).ConfigureAwait(false);

            if (sameHost && response.Headers.TryGetValues("Set-Cookie", out var setCookies))
                _session.ApplySetCookie(setCookies);

            if (!_followRedirects || hop >= MaxRedirects || !IsRedirect(response.StatusCode)
                || response.Headers.Location is not { } location || current.RequestUri == null)
            {
                return response;
            }

            var next = BuildRedirect(current, new Uri(current.RequestUri, location), response.StatusCode);
            if (next == null) return response;
            response.Dispose();
            current = next;
        }
    }

    private static bool IsRedirect(HttpStatusCode code) => code is HttpStatusCode.MovedPermanently
        or HttpStatusCode.Found or HttpStatusCode.SeeOther
        or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static HttpRequestMessage? BuildRedirect(HttpRequestMessage previous, Uri target, HttpStatusCode code)
    {
        bool keepMethod = code is HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
        // 307/308 must resend the body; it may already be consumed, so stop there.
        if (keepMethod && previous.Content != null) return null;

        var method = keepMethod || previous.Method == HttpMethod.Head ? previous.Method : HttpMethod.Get;
        var next = new HttpRequestMessage(method, target) { Version = previous.Version };
        foreach (var h in previous.Headers)
        {
            if (h.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase)
                || h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)) continue;
            next.Headers.TryAddWithoutValidation(h.Key, h.Value);
        }
        return next;
    }
}
