using System;
using System.Windows.Media;
using ElegantNoti.Helpers;
using ElegantNoti.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ElegantNoti.ViewModels;

public sealed partial class NotificationViewModel : ObservableObject
{
    public NotificationViewModel(NotificationRecord record)
    {
        Record = record;
        _isRead = record.IsRead;
    }

    public NotificationRecord Record { get; }

    public long Id => Record.RowId;
    public string AppId => Record.AppId;
    public string AppName => Record.AppName;
    public string Title => Record.Title;
    public string Body => Record.Body;
    public DateTimeOffset Timestamp => Record.Timestamp;
    public bool HasBody => !string.IsNullOrWhiteSpace(Record.Body);

    // Stored paths may point to the pre-rename data folder; fall back to the current icon cache.
    public ImageSource? Icon => IconCache.Get(Record.IconPath) ?? IconCache.Get(AppPaths.IconFileFor(Record.AppId));
    public Brush AvatarBrush => Avatar.BrushFor(Record.AppId);
    public string Initial => Avatar.InitialOf(Record.AppName);

    public string TimeAgo => TimeFormat.Relative(Record.Timestamp);
    public string FullTime => TimeFormat.Full(Record.Timestamp);

    [ObservableProperty]
    private bool _isRead;

    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>True briefly after arrival; drives the slide-in animation.</summary>
    [ObservableProperty]
    private bool _isNew;

    /// <summary>True for a while after arrival; drives the card highlight in full mode.</summary>
    [ObservableProperty]
    private bool _isHighlighted;

    partial void OnIsReadChanged(bool value) => Record.IsRead = value;

    public void RefreshTime() => OnPropertyChanged(nameof(TimeAgo));

    public void RefreshIcon() => OnPropertyChanged(nameof(Icon));

    public bool Matches(string query) =>
        AppName.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Body.Contains(query, StringComparison.CurrentCultureIgnoreCase);
}
