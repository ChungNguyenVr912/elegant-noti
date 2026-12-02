using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using ElegantNoti.Helpers;
using ElegantNoti.Models;
using ElegantNoti.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ElegantNoti.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly HistoryStore _store;
    private readonly SettingsService _settings;

    public ObservableCollection<NotificationViewModel> Items { get; } = new();
    public ListCollectionView View { get; }

    /// <summary>Raised for each new, visible, non-muted notification (UI thread).</summary>
    public event Action<NotificationViewModel>? NewArrived;

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _unreadOnly;
    [ObservableProperty] private bool _groupByApp;
    [ObservableProperty] private int _unreadCount;
    [ObservableProperty] private NotificationViewModel? _latestUnread;
    [ObservableProperty] private bool _accessDenied;
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private string _compactHeadline = "Không có thông báo mới";
    [ObservableProperty] private string _compactSubline = "Nhấp đúp để mở danh sách";

    /// <summary>Compact header: logged-in employee name, else the app name.</summary>
    [ObservableProperty] private string _headerName = "ElegantNoti";

    // Company check-in status (set by App from AttendanceService)
    [ObservableProperty] private bool _attendanceKnown;
    [ObservableProperty] private bool _attendanceCheckedIn;
    [ObservableProperty] private bool _attendanceNeedsAttention;
    [ObservableProperty] private string _attendanceText = "";

    /// <summary>"Bỏ qua hôm nay" pressed on the banner or compact window.</summary>
    public event Action? SkipAttendanceRequested;

    [RelayCommand]
    private void SkipAttendance() => SkipAttendanceRequested?.Invoke();

    /// <summary>
    /// Adds the check-in reminder as a notification card, replacing today's previous reminder
    /// so repeated polls do not pile up cards.
    /// </summary>
    public void ShowReminder(NotificationRecord record)
    {
        var today = DateTimeOffset.Now.Date;
        foreach (var old in Items.Where(i => i.AppId == record.AppId && i.Timestamp.LocalDateTime.Date == today).ToList())
        {
            _store.Delete(old.Id);
            Items.Remove(old);
        }
        if (_store.TryInsert(record)) AddIncoming(record);
        else Recount();
    }

    public MainViewModel(HistoryStore store, SettingsService settings)
    {
        _store = store;
        _settings = settings;

        View = (ListCollectionView)CollectionViewSource.GetDefaultView(Items);
        View.SortDescriptions.Add(new SortDescription(nameof(NotificationViewModel.Timestamp), ListSortDirection.Descending));
        View.Filter = Filter;

        _unreadOnly = settings.Current.UnreadOnly;
        _groupByApp = settings.Current.GroupByApp;
        ApplyGrouping();

        _settings.RulesChanged += () =>
        {
            RefreshView();
            Recount();
        };
    }

    public void Load()
    {
        foreach (var record in _store.LoadAll())
            Items.Add(new NotificationViewModel(record));
        Recount();
    }

    /// <summary>Called on the UI thread when the listener stored a new notification.</summary>
    public void AddIncoming(NotificationRecord record)
    {
        bool muted = _settings.IsMuted(record.AppId);
        if (muted)
        {
            record.IsRead = true;
            _store.SetRead(record.RowId, true);
        }

        var vm = new NotificationViewModel(record);
        bool announce = !muted && !_settings.IsHidden(record.AppId);

        // Older cards of this app may have been loaded before its icon was cached.
        if (vm.Icon != null)
            foreach (var other in Items)
                if (other.AppId == record.AppId && other.Icon == null) other.RefreshIcon();

        // Set before adding so the card's container is created with IsNew already true.
        if (announce) MarkNewBriefly(vm);

        Items.Add(vm);
        Recount();

        if (announce) NewArrived?.Invoke(vm);
    }

    private void MarkNewBriefly(NotificationViewModel vm)
    {
        vm.IsNew = true;
        vm.IsHighlighted = true;

        // Slide-in flag: short, so re-realized containers don't replay the animation.
        After(TimeSpan.FromSeconds(1), () => vm.IsNew = false);
        // Highlight lasts as long as the glow effect.
        After(TimeSpan.FromSeconds(Math.Clamp(_settings.Current.GlowSeconds, 1, 30)), () => vm.IsHighlighted = false);
    }

    private static void After(TimeSpan delay, Action action)
    {
        var timer = new DispatcherTimer { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    public void MarkRead(NotificationViewModel item)
    {
        if (!item.IsRead) SetRead(item, true);
    }

    private bool Filter(object obj)
    {
        if (obj is not NotificationViewModel n) return false;
        if (_settings.IsHidden(n.AppId)) return false;
        if (UnreadOnly && n.IsRead) return false;
        var query = SearchText.Trim();
        return query.Length == 0 || n.Matches(query);
    }

    partial void OnSearchTextChanged(string value) => RefreshView();

    partial void OnUnreadOnlyChanged(bool value)
    {
        _settings.Current.UnreadOnly = value;
        _settings.Save();
        RefreshView();
    }

    partial void OnGroupByAppChanged(bool value)
    {
        _settings.Current.GroupByApp = value;
        _settings.Save();
        ApplyGrouping();
    }

    private void ApplyGrouping()
    {
        View.GroupDescriptions.Clear();
        if (GroupByApp)
            View.GroupDescriptions.Add(new PropertyGroupDescription(nameof(NotificationViewModel.AppName)));
    }

    public void RefreshView()
    {
        View.Refresh();
        IsEmpty = View.IsEmpty;
    }

    public void Recount()
    {
        var visibleUnread = Items.Where(i => !i.IsRead && !_settings.IsHidden(i.AppId)).ToList();
        UnreadCount = visibleUnread.Count;
        LatestUnread = visibleUnread.OrderByDescending(i => i.Timestamp).FirstOrDefault();

        CompactHeadline = UnreadCount > 0 ? $"{UnreadCount} thông báo chưa đọc" : "Không có thông báo mới";
        CompactSubline = LatestUnread != null
            ? $"{LatestUnread.AppName} · {LatestUnread.Title}"
            : "Nhấp đúp để mở danh sách";

        IsEmpty = View.IsEmpty;
    }

    public void RefreshTimes()
    {
        foreach (var item in Items) item.RefreshTime();
    }

    [RelayCommand]
    private void ItemClick(NotificationViewModel? item)
    {
        if (item == null) return;
        if (!item.IsRead) SetRead(item, true);
        item.IsHighlighted = false; // seen: drop the arrival highlight
        item.IsExpanded = !item.IsExpanded;
    }

    [RelayCommand]
    private void ToggleRead(NotificationViewModel? item)
    {
        if (item != null) SetRead(item, !item.IsRead);
    }

    private void SetRead(NotificationViewModel item, bool read)
    {
        item.IsRead = read;
        _store.SetRead(item.Id, read);
        Recount();
    }

    [RelayCommand]
    private void Delete(NotificationViewModel? item)
    {
        if (item == null) return;
        _store.Delete(item.Id);
        Items.Remove(item);
        Recount();
    }

    [RelayCommand]
    private void Copy(NotificationViewModel? item)
    {
        if (item == null) return;
        try
        {
            Clipboard.SetText(item.HasBody ? $"{item.Title}{Environment.NewLine}{item.Body}" : item.Title);
        }
        catch (Exception ex)
        {
            Log.Write(ex, "Copy");
        }
    }

    [RelayCommand]
    public void MarkAllRead()
    {
        _store.MarkAllRead();
        foreach (var item in Items) item.IsRead = true;
        Recount();
    }

    [RelayCommand]
    private void ClearAll()
    {
        if (Items.Count == 0) return;
        var answer = MessageBox.Show("Xóa toàn bộ lịch sử thông báo?", "ElegantNoti",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        _store.DeleteAll();
        Items.Clear();
        Recount();
    }

    [RelayCommand]
    private void ClearGroup(CollectionViewGroup? group)
    {
        if (group == null) return;
        var appIds = group.Items.OfType<NotificationViewModel>().Select(i => i.AppId).Distinct().ToList();
        foreach (var appId in appIds)
        {
            _store.DeleteByApp(appId);
            foreach (var item in Items.Where(i => i.AppId == appId).ToList()) Items.Remove(item);
        }
        Recount();
    }

    [RelayCommand]
    private void OpenNotificationPrivacy()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:privacy-notifications") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Write(ex, "OpenPrivacySettings");
        }
    }
}
