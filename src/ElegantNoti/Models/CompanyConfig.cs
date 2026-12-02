using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ElegantNoti.Models;

/// <summary>
/// Company website endpoints, edited by hand in %LOCALAPPDATA%\ElegantNoti\company.json.
/// Endpoints are paths relative to <see cref="Domain"/> or absolute URLs.
/// Defaults below are the production values; they seed a new company.json and fill missing keys.
/// </summary>
public sealed class CompanyConfig
{
    [JsonPropertyName("domain")]
    public string Domain { get; set; } = "https://bcs.cathaylife.com.vn";

    /// <summary>Page opened in the login window.</summary>
    [JsonPropertyName("loginEndpoint")]
    public string LoginEndpoint { get; set; } = "/ui/login";

    /// <summary>GET API returning the logged-in employee as JSON; called at startup.</summary>
    [JsonPropertyName("checkLoginEndpoint")]
    public string CheckLoginEndpoint { get; set; } = "/servlet/HttpDispatcher/ZZZZ_0100/isLogin";

    /// <summary>
    /// GET API answering {"result":{"result":"DO_NOT_CHECKIN"},…} when the user has not checked in today.
    /// </summary>
    [JsonPropertyName("checkAttendanceEndpoint")]
    public string CheckAttendanceEndpoint { get; set; } = "/servlet/HttpDispatcher/AKJ0_0100/checkAttendance";

    [JsonPropertyName("attendanceReminder")]
    public AttendanceReminderConfig AttendanceReminder { get; set; } = new();

    [JsonIgnore] public Uri? CheckAttendanceUri => Resolve(CheckAttendanceEndpoint);

    [JsonIgnore]
    public Uri? DomainUri =>
        Uri.TryCreate(Domain.Trim(), UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? u : null;

    [JsonIgnore] public Uri? LoginUri => Resolve(LoginEndpoint);
    [JsonIgnore] public Uri? CheckLoginUri => Resolve(CheckLoginEndpoint);

    /// <summary>Absolute endpoint URL, or null when the endpoint or domain is missing/invalid.</summary>
    public Uri? Resolve(string endpoint)
    {
        var e = endpoint.Trim();
        if (e.Length == 0) return null;
        if (Uri.TryCreate(e, UriKind.Absolute, out var abs)
            && (abs.Scheme == Uri.UriSchemeHttps || abs.Scheme == Uri.UriSchemeHttp))
        {
            return abs;
        }
        return DomainUri is { } d && Uri.TryCreate(d, e, out var rel) ? rel : null;
    }
}

/// <summary>When to poll checkAttendance and remind the user who has not checked in.</summary>
public sealed class AttendanceReminderConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>Local time "HH:mm" the reminder window opens.</summary>
    [JsonPropertyName("startTime")]
    public string StartTime { get; set; } = "08:00";

    /// <summary>Local time "HH:mm" the reminder window closes (exclusive).</summary>
    [JsonPropertyName("endTime")]
    public string EndTime { get; set; } = "09:00";

    [JsonPropertyName("intervalMinutes")]
    public int IntervalMinutes { get; set; } = 5;

    /// <summary>ISO weekdays the reminder runs on: 1 = Monday … 7 = Sunday.</summary>
    [JsonPropertyName("workDays")]
    public List<int> WorkDays { get; set; } = new() { 1, 2, 3, 4, 5 };

    [JsonIgnore]
    public TimeSpan Interval => TimeSpan.FromMinutes(Math.Clamp(IntervalMinutes, 1, 240));

    /// <summary>True when <paramref name="now"/> is a work day inside [StartTime, EndTime).</summary>
    public bool IsActive(DateTime now)
    {
        if (!Enabled) return false;
        int isoDay = now.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)now.DayOfWeek;
        if (!WorkDays.Contains(isoDay)) return false;
        if (!TryParseTime(StartTime, out var start) || !TryParseTime(EndTime, out var end)) return false;
        return now.TimeOfDay >= start && now.TimeOfDay < end;
    }

    private static bool TryParseTime(string value, out TimeSpan time) =>
        TimeSpan.TryParseExact(value.Trim(), new[] { @"h\:mm", @"hh\:mm" },
            System.Globalization.CultureInfo.InvariantCulture, out time);
}

/// <summary>Response of the check-login API. Kept in memory only, never written to disk or log.</summary>
public sealed class EmployeeInfo
{
    public string? Position { get; set; }
    public string? EmpName { get; set; }
    public string? DivShortName { get; set; }
    public List<string>? Roles { get; set; }
    public string? EmpId { get; set; }
    public string? EmpNo { get; set; }
    public string? BirthDay { get; set; }
    public string? PositionName { get; set; }
    public string? DivNo { get; set; }
    public string? DivNo2 { get; set; }
}
