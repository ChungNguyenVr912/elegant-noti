using System;
using System.Globalization;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Threading;
using ElegantNoti.Helpers;
using ElegantNoti.Models;

namespace ElegantNoti.Services;

public enum AttendanceState { Unknown, Checking, CheckedIn, NotCheckedIn, SessionExpired, Error }

/// <summary>
/// Polls the company checkAttendance API (plain text "DO_NOT_CHECKIN" = not checked in)
/// inside the reminder window from company.json, and asks the UI to remind the user.
/// Lives on the UI thread (DispatcherTimer); events are raised on the UI thread.
/// </summary>
public sealed class AttendanceService
{
    public const string ReminderAppId = "ElegantNoti.Attendance";
    public const string NotCheckedInText = "DO_NOT_CHECKIN";

    private readonly CompanySessionService _session;
    private readonly CompanyConfigService _config;
    private readonly SettingsService _settings;
    private readonly DispatcherTimer _timer;
    private DateTime _lastCheck = DateTime.MinValue;
    private bool _busy;

    public AttendanceState State { get; private set; }
    public string Detail { get; private set; } = "";
    public DateTime? LastCheckedAt { get; private set; }

    /// <summary>State, skip or reminder window changed.</summary>
    public event Action? Changed;

    /// <summary>A poll inside the reminder window found the user not checked in (and not skipped).</summary>
    public event Action? ReminderDue;

    public AttendanceService(CompanySessionService session, CompanyConfigService config, SettingsService settings)
    {
        _session = session;
        _config = config;
        _settings = settings;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += async (_, _) => await TickAsync();
    }

    private static string Today => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public bool IsSkippedToday => _settings.Current.AttendanceSkippedDate == Today;

    /// <summary>Not checked in, not skipped, and inside today's reminder window: the badge/banner should nag.</summary>
    public bool NeedsAttention =>
        State == AttendanceState.NotCheckedIn && !IsSkippedToday
        && _config.Load(out _)?.AttendanceReminder.IsActive(DateTime.Now) == true;

    public void Start()
    {
        _timer.Start();
        // Status for Settings/badge at startup; when locked, the check runs on return instead.
        if (_session.HasSession && _session.CanRunAutomatic) _ = CheckAsync(remind: true);
    }

    public void Stop() => _timer.Stop();

    /// <summary>Stops reminders until tomorrow.</summary>
    public void SkipToday()
    {
        _settings.Current.AttendanceSkippedDate = Today;
        _settings.Save();
        Log.Write("Attendance reminder skipped for today");
        Changed?.Invoke();
    }

    public void UnskipToday()
    {
        _settings.Current.AttendanceSkippedDate = null;
        _settings.Save();
        Changed?.Invoke();
    }

    private Task TickAsync() => CheckIfDueAsync(ignoreInterval: false);

    /// <summary>
    /// Polls when inside the reminder window, logged in, not skipped, not yet checked in today
    /// and the PC is in use. <paramref name="ignoreInterval"/> is used when the user comes back.
    /// </summary>
    public async Task CheckIfDueAsync(bool ignoreInterval)
    {
        var now = DateTime.Now;

        // A new day: yesterday's result no longer says anything.
        if (LastCheckedAt is { } last && last.Date != now.Date && State is AttendanceState.CheckedIn or AttendanceState.NotCheckedIn)
            SetState(AttendanceState.Unknown, "");

        if (!_session.CanRunAutomatic) return; // locked / display off / asleep
        var reminder = _config.Load(out _)?.AttendanceReminder;
        if (reminder == null || !reminder.IsActive(now)) return;
        if (!_session.HasSession || IsSkippedToday) return;
        if (State == AttendanceState.CheckedIn && LastCheckedAt?.Date == now.Date) return;
        if (!ignoreInterval && now - _lastCheck < reminder.Interval) return;

        await CheckAsync(remind: true);
    }

    /// <summary>Calls checkAttendance now. With <paramref name="remind"/>, raises ReminderDue when appropriate.</summary>
    public async Task<AttendanceState> CheckAsync(bool remind)
    {
        if (_busy) return State;
        var config = _config.Load(out var error);
        if (config?.CheckAttendanceUri is not { } uri)
        {
            SetState(AttendanceState.Error, error ?? "company.json thiếu \"checkAttendanceEndpoint\" hợp lệ.");
            return State;
        }
        if (_session.Current is not { IsComplete: true })
        {
            SetState(AttendanceState.SessionExpired, "Chưa đăng nhập");
            return State;
        }

        _busy = true;
        _lastCheck = DateTime.Now;
        SetState(AttendanceState.Checking, Detail);
        try
        {
            using var client = _session.CreateHttpClient(followRedirects: false);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd("text/plain, */*");
            using var response = await client.SendAsync(request);
            int code = (int)response.StatusCode;
            var raw = await response.Content.ReadAsStringAsync();
            var text = raw.Trim();
            ResponseDump.Write("checkAttendance", response, raw);
            AppendHistory(code, response.Content.Headers.ContentType?.ToString(), raw);

            if (code is 401 or 403 or (>= 300 and < 400) || (response.IsSuccessStatusCode && text.StartsWith('<')))
            {
                // Redirect / HTML login page: the session is gone.
                Log.Write($"Check-attendance: HTTP {code}, session expired");
                _session.MarkExpired();
                SetState(AttendanceState.SessionExpired, $"HTTP {code}");
            }
            else if (!response.IsSuccessStatusCode)
            {
                Log.Write($"Check-attendance: HTTP {code}");
                SetState(AttendanceState.Error, $"HTTP {code}");
            }
            else if (text.Trim('"').Length == 0)
            {
                // Empty body: format not understood yet, so do not claim "checked in".
                Log.Write($"Check-attendance: HTTP {code} empty body");
                SetState(AttendanceState.Error, "phản hồi rỗng (xem responses\\checkAttendance.txt)");
            }
            else if (ParseResult(text, out var token, out var apiError))
            {
                // Logged to learn the values other than DO_NOT_CHECKIN that the API returns.
                Log.Write($"Check-attendance: HTTP {code} result=\"{token}\"");
                bool notCheckedIn = token.Equals(NotCheckedInText, StringComparison.OrdinalIgnoreCase);
                SetState(notCheckedIn ? AttendanceState.NotCheckedIn : AttendanceState.CheckedIn, token);
            }
            else
            {
                Log.Write($"Check-attendance: HTTP {code} not understood: {apiError}");
                SetState(AttendanceState.Error, apiError);
            }
        }
        catch (Exception ex)
        {
            Log.Write(ex, "CheckAttendance");
            SetState(AttendanceState.Error, ex.Message);
        }
        finally
        {
            _busy = false;
        }

        if (remind && NeedsAttention) ReminderDue?.Invoke();
        return State;
    }

    /// <summary>
    /// Reads the status token. The API answers
    /// {"result":{"result":"DO_NOT_CHECKIN"},"title":…,"ErrMsg":{"returnCode":0,"msgDesc":"",…}};
    /// a bare text/JSON-string body is accepted too. A non-zero ErrMsg.returnCode is an error.
    /// </summary>
    internal static bool ParseResult(string text, out string token, out string error)
    {
        token = "";
        error = "";
        if (!text.StartsWith('{'))
        {
            token = text.Trim('"').Trim();
            if (token.Length > 0) return true;
            error = "phản hồi rỗng";
            return false;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(text);
            var root = doc.RootElement;

            if (root.TryGetProperty("ErrMsg", out var err) && err.ValueKind == System.Text.Json.JsonValueKind.Object
                && err.TryGetProperty("returnCode", out var rc) && rc.TryGetInt32(out var returnCode) && returnCode != 0)
            {
                var desc = err.TryGetProperty("msgDesc", out var d) ? d.ToString() : "";
                error = $"API báo lỗi (returnCode {returnCode}){(desc.Length > 0 ? ": " + desc : "")}";
                return false;
            }

            if (root.TryGetProperty("result", out var result))
            {
                var inner = result.ValueKind == System.Text.Json.JsonValueKind.Object && result.TryGetProperty("result", out var r)
                    ? r : result;
                if (inner.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    token = inner.GetString()!.Trim();
                    if (token.Length > 0) return true;
                }
                else if (inner.ValueKind is not (System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined))
                {
                    token = inner.GetRawText(); // unexpected shape: keep it visible in the log/status
                    return true;
                }
            }
            error = "không có result.result trong phản hồi (xem responses\\checkAttendance.txt)";
            return false;
        }
        catch (System.Text.Json.JsonException)
        {
            error = "phản hồi không phải JSON hợp lệ (xem responses\\checkAttendance.txt)";
            return false;
        }
    }

    /// <summary>One line per call in responses\checkAttendance-history.txt, to see how the answer changes over the day.</summary>
    private static void AppendHistory(int code, string? contentType, string body)
    {
        try
        {
            System.IO.Directory.CreateDirectory(ResponseDump.Dir);
            var path = System.IO.Path.Combine(ResponseDump.Dir, "checkAttendance-history.txt");
            var file = new System.IO.FileInfo(path);
            if (file.Exists && file.Length > 512_000) file.Delete();
            var oneLine = body.Replace("\r", "\\r").Replace("\n", "\\n");
            if (oneLine.Length > 500) oneLine = oneLine[..500] + "…";
            System.IO.File.AppendAllText(path,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\tHTTP {code}\t{contentType ?? "-"}\t[{oneLine}]{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            Log.Write(ex, "AttendanceHistory");
        }
    }

    /// <summary>Short Vietnamese status for the UI.</summary>
    public string StatusText
    {
        get
        {
            string at = LastCheckedAt is { } t ? $" · kiểm tra lúc {t:HH:mm}" : "";
            return State switch
            {
                AttendanceState.CheckedIn => $"Đã check-in{at}",
                AttendanceState.NotCheckedIn => (IsSkippedToday ? "Chưa check-in (đã bỏ qua nhắc hôm nay)" : "Chưa check-in") + at,
                AttendanceState.Checking => "Đang kiểm tra check-in...",
                AttendanceState.SessionExpired => "Không kiểm tra được check-in: phiên đăng nhập hết hạn",
                AttendanceState.Error => $"Không kiểm tra được check-in: {Detail}",
                _ => "Chưa kiểm tra check-in",
            };
        }
    }

    private void SetState(AttendanceState state, string detail)
    {
        State = state;
        Detail = detail;
        if (state is not (AttendanceState.Checking or AttendanceState.Unknown)) LastCheckedAt = DateTime.Now;
        Changed?.Invoke();
    }
}
