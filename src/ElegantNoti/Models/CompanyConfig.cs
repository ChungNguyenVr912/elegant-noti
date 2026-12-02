using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ElegantNoti.Models;

/// <summary>
/// Company website endpoints, edited by hand in %LOCALAPPDATA%\ElegantNoti\company.json.
/// Endpoints are paths relative to <see cref="Domain"/> or absolute URLs.
/// </summary>
public sealed class CompanyConfig
{
    [JsonPropertyName("domain")]
    public string Domain { get; set; } = "";

    /// <summary>Page opened in the login window.</summary>
    [JsonPropertyName("loginEndpoint")]
    public string LoginEndpoint { get; set; } = "";

    /// <summary>GET API returning the logged-in employee as JSON; called at startup.</summary>
    [JsonPropertyName("checkLoginEndpoint")]
    public string CheckLoginEndpoint { get; set; } = "";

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
