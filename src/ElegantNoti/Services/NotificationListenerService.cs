using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ElegantNoti.Helpers;
using ElegantNoti.Interop;
using ElegantNoti.Models;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace ElegantNoti.Services;

/// <summary>
/// Mirrors Windows toast notifications via UserNotificationListener.
/// The NotificationChanged event is unavailable to unpackaged desktop apps,
/// so we poll and diff by a stable key instead.
/// </summary>
public sealed class NotificationListenerService : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(1500);

    private readonly HistoryStore _store;
    private readonly UserNotificationListener _listener = UserNotificationListener.Current;
    private readonly Dictionary<string, string?> _iconPaths = new();
    private HashSet<string> _seen = new();
    private CancellationTokenSource? _cts;

    /// <summary>Raised on a background thread for every newly stored notification.</summary>
    public event Action<NotificationRecord>? NotificationArrived;

    public NotificationListenerService(HistoryStore store) => _store = store;

    /// <summary>Must be called from the UI thread.</summary>
    public async Task<UserNotificationListenerAccessStatus> RequestAccessAsync()
    {
        try
        {
            return await _listener.RequestAccessAsync();
        }
        catch (Exception ex)
        {
            Log.Write(ex, "RequestAccess");
            return UserNotificationListenerAccessStatus.Denied;
        }
    }

    public UserNotificationListenerAccessStatus GetAccessStatus()
    {
        try { return _listener.GetAccessStatus(); }
        catch { return UserNotificationListenerAccessStatus.Denied; }
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => LoopAsync(token));
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            do
            {
                try
                {
                    await PollAsync();
                }
                catch (Exception ex)
                {
                    Log.Write(ex, "Poll");
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    private async Task PollAsync()
    {
        IReadOnlyList<UserNotification> list = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
        var current = new HashSet<string>();

        foreach (var n in list)
        {
            string appId = SafeAppId(n);
            string key = $"{appId}|{n.Id}|{n.CreationTime.ToUnixTimeMilliseconds()}";
            current.Add(key);
            if (_seen.Contains(key)) continue;

            var record = await BuildRecordAsync(n, appId, key);
            if (record != null && _store.TryInsert(record))
                NotificationArrived?.Invoke(record);
        }

        _seen = current;
    }

    private async Task<NotificationRecord?> BuildRecordAsync(UserNotification n, string appId, string key)
    {
        var texts = ExtractTexts(n);
        if (texts.Count == 0) return null;

        string appName = "Ứng dụng";
        try
        {
            var name = n.AppInfo?.DisplayInfo?.DisplayName;
            if (!string.IsNullOrWhiteSpace(name)) appName = name;
        }
        catch
        {
            // Some system apps throw when queried for display info.
        }

        return new NotificationRecord
        {
            Key = key,
            AppId = appId,
            AppName = appName,
            Title = texts[0],
            Body = string.Join(Environment.NewLine, texts.Skip(1)),
            Timestamp = n.CreationTime,
            IsRead = false,
            IconPath = await GetIconPathAsync(n, appId),
        };
    }

    private static List<string> ExtractTexts(UserNotification n)
    {
        try
        {
            var visual = n.Notification?.Visual;
            if (visual == null) return new List<string>();

            var binding = visual.GetBinding(KnownNotificationBindings.ToastGeneric) ?? visual.Bindings.FirstOrDefault();
            if (binding == null) return new List<string>();

            return binding.GetTextElements()
                .Select(t => t.Text?.Trim() ?? "")
                .Where(t => t.Length > 0)
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Write(ex, "ExtractTexts");
            return new List<string>();
        }
    }

    private static string SafeAppId(UserNotification n)
    {
        try
        {
            var id = n.AppInfo?.AppUserModelId;
            if (!string.IsNullOrEmpty(id)) return id;
        }
        catch
        {
            // ignored
        }
        return "unknown";
    }

    private async Task<string?> GetIconPathAsync(UserNotification n, string appId)
    {
        if (_iconPaths.TryGetValue(appId, out var cached)) return cached;

        string? path = null;
        try
        {
            var file = AppPaths.IconFileFor(appId);

            if (File.Exists(file))
            {
                path = file;
            }
            else if (appId != "unknown" && ShellIcon.TrySavePng(appId, file))
            {
                path = file;
            }
            else if (n.AppInfo?.DisplayInfo?.GetLogo(new Windows.Foundation.Size(64, 64)) is { } logo)
            {
                using var ras = await logo.OpenReadAsync();
                using var input = ras.AsStreamForRead();
                using (var output = File.Create(file))
                {
                    await input.CopyToAsync(output);
                }
                path = new FileInfo(file).Length > 0 ? file : null;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"[Icon] {appId}: {ex.Message}");
        }

        _iconPaths[appId] = path;
        return path;
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }
}
