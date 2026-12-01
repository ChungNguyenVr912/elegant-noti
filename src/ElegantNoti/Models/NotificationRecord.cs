using System;

namespace ElegantNoti.Models;

/// <summary>A notification as persisted in the history database.</summary>
public sealed class NotificationRecord
{
    public long RowId { get; set; }

    /// <summary>Stable dedupe key: appId|windowsId|creationTime.</summary>
    public string Key { get; set; } = "";

    public string AppId { get; set; } = "";
    public string AppName { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset Timestamp { get; set; }
    public bool IsRead { get; set; }
    public string? IconPath { get; set; }
}
