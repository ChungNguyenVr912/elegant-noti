using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ElegantNoti.Models;

public sealed class AppSettings
{
    public bool AlwaysOnTop { get; set; }
    public double Opacity { get; set; } = 1.0;

    /// <summary>Custom background colour "#RRGGBB"; null = the theme's colours.</summary>
    public string? BackgroundColor { get; set; }

    /// <summary>Custom accent colour "#RRGGBB" (buttons, sliders, toggles, highlights); null = theme.</summary>
    public string? AccentColor { get; set; }

    /// <summary>When true, Opacity fades only backgrounds; text and icons stay opaque.</summary>
    public bool OpacityBackgroundOnly { get; set; }
    public bool CompactMode { get; set; }
    public bool ClickThrough { get; set; }
    public bool StartWithWindows { get; set; }
    public int RetentionDays { get; set; } = 30;

    /// <summary>"System", "Dark" or "Light".</summary>
    public string Theme { get; set; } = "System";

    /// <summary>Show a drop-down toast under the compact window for new notifications.</summary>
    public bool CompactToastEnabled { get; set; } = true;

    /// <summary>How long the compact drop-down toast stays visible.</summary>
    public double CompactToastSeconds { get; set; } = 4;

    /// <summary>How long the glowing border beam runs after a new notification.</summary>
    /// <remarks>Serialized as "WaveSeconds" to keep values saved by older versions.</remarks>
    [JsonPropertyName("WaveSeconds")]
    public double GlowSeconds { get; set; } = 10;

    /// <summary>"yyyy-MM-dd" of the day the user chose to skip check-in reminders.</summary>
    public string? AttendanceSkippedDate { get; set; }

    /// <summary>Older versions stored the company URL here; now migrated into company.json.</summary>
    [Obsolete("Use company.json (CompanyConfigService); kept only to migrate old settings.")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CompanySiteUrl { get; set; }

    public bool GroupByApp { get; set; }
    public bool UnreadOnly { get; set; }

    public double? MainLeft { get; set; }
    public double? MainTop { get; set; }
    public double? MainWidth { get; set; }
    public double? MainHeight { get; set; }
    public double? CompactLeft { get; set; }
    public double? CompactTop { get; set; }

    /// <summary>Per-app rules keyed by AppUserModelId.</summary>
    public Dictionary<string, AppRule> AppRules { get; set; } = new();
}

public sealed class AppRule
{
    public string AppName { get; set; } = "";

    /// <summary>Hidden apps are still recorded but never shown or counted.</summary>
    public bool Hidden { get; set; }

    /// <summary>While muted, new notifications arrive already marked as read.</summary>
    public DateTimeOffset? MutedUntil { get; set; }
}
