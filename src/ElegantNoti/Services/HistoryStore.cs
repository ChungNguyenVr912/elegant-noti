using System;
using System.Collections.Generic;
using ElegantNoti.Models;
using Microsoft.Data.Sqlite;

namespace ElegantNoti.Services;

/// <summary>
/// SQLite-backed notification history. Thread-safe (single connection guarded by a lock).
/// Deletions are soft (tombstones) so notifications still present in Action Center
/// are not re-imported after the user removed them.
/// </summary>
public sealed class HistoryStore : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly object _gate = new();

    public HistoryStore(string dbPath)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();
        _conn = new SqliteConnection(cs);
        _conn.Open();

        Exec("PRAGMA journal_mode=WAL;");
        Exec(@"CREATE TABLE IF NOT EXISTS notifications (
                 id        INTEGER PRIMARY KEY AUTOINCREMENT,
                 nkey      TEXT    NOT NULL UNIQUE,
                 app_id    TEXT    NOT NULL,
                 app_name  TEXT    NOT NULL,
                 title     TEXT    NOT NULL,
                 body      TEXT    NOT NULL,
                 ts        INTEGER NOT NULL,
                 is_read   INTEGER NOT NULL DEFAULT 0,
                 deleted   INTEGER NOT NULL DEFAULT 0,
                 icon_path TEXT
               );");
        Exec("CREATE INDEX IF NOT EXISTS ix_notifications_ts ON notifications(ts DESC);");
    }

    /// <summary>Inserts the record unless its key already exists. Returns true when inserted.</summary>
    public bool TryInsert(NotificationRecord r)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"INSERT OR IGNORE INTO notifications
                (nkey, app_id, app_name, title, body, ts, is_read, icon_path)
                VALUES ($k, $a, $n, $t, $b, $ts, $r, $i);";
            cmd.Parameters.AddWithValue("$k", r.Key);
            cmd.Parameters.AddWithValue("$a", r.AppId);
            cmd.Parameters.AddWithValue("$n", r.AppName);
            cmd.Parameters.AddWithValue("$t", r.Title);
            cmd.Parameters.AddWithValue("$b", r.Body);
            cmd.Parameters.AddWithValue("$ts", r.Timestamp.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$r", r.IsRead ? 1 : 0);
            cmd.Parameters.AddWithValue("$i", (object?)r.IconPath ?? DBNull.Value);
            if (cmd.ExecuteNonQuery() == 0) return false;

            using var idCmd = _conn.CreateCommand();
            idCmd.CommandText = "SELECT last_insert_rowid();";
            r.RowId = (long)idCmd.ExecuteScalar()!;
            return true;
        }
    }

    public List<NotificationRecord> LoadAll(int limit = 2000)
    {
        var list = new List<NotificationRecord>();
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"SELECT id, nkey, app_id, app_name, title, body, ts, is_read, icon_path
                                FROM notifications WHERE deleted = 0 ORDER BY ts DESC LIMIT $l;";
            cmd.Parameters.AddWithValue("$l", limit);
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
            {
                list.Add(new NotificationRecord
                {
                    RowId = rd.GetInt64(0),
                    Key = rd.GetString(1),
                    AppId = rd.GetString(2),
                    AppName = rd.GetString(3),
                    Title = rd.GetString(4),
                    Body = rd.GetString(5),
                    Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(rd.GetInt64(6)),
                    IsRead = rd.GetInt64(7) != 0,
                    IconPath = rd.IsDBNull(8) ? null : rd.GetString(8),
                });
            }
        }
        return list;
    }

    /// <summary>Distinct apps that ever sent a notification (including deleted ones).</summary>
    public List<(string AppId, string AppName, string? IconPath)> GetApps()
    {
        var list = new List<(string, string, string?)>();
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"SELECT app_id, MAX(app_name), MAX(icon_path) FROM notifications
                                GROUP BY app_id ORDER BY MAX(app_name) COLLATE NOCASE;";
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
                list.Add((rd.GetString(0), rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2)));
        }
        return list;
    }

    public void SetRead(long id, bool read) =>
        Exec("UPDATE notifications SET is_read = $r WHERE id = $id;", ("$r", read ? 1 : 0), ("$id", id));

    public void MarkAllRead() => Exec("UPDATE notifications SET is_read = 1 WHERE is_read = 0;");

    public void Delete(long id) => Exec("UPDATE notifications SET deleted = 1 WHERE id = $id;", ("$id", id));

    public void DeleteByApp(string appId) =>
        Exec("UPDATE notifications SET deleted = 1 WHERE app_id = $a;", ("$a", appId));

    public void DeleteAll() => Exec("UPDATE notifications SET deleted = 1;");

    /// <summary>Physically removes rows older than the retention window.</summary>
    public void Purge(int retentionDays)
    {
        if (retentionDays <= 0) return;
        var cutoff = DateTimeOffset.Now.AddDays(-retentionDays).ToUnixTimeMilliseconds();
        Exec("DELETE FROM notifications WHERE ts < $c;", ("$c", cutoff));
    }

    private void Exec(string sql, params (string Name, object Value)[] args)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
            cmd.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        lock (_gate) _conn.Dispose();
    }
}
