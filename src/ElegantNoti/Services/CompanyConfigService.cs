using System;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using ElegantNoti.Helpers;
using ElegantNoti.Models;

namespace ElegantNoti.Services;

/// <summary>
/// Reads company.json. The file is re-read on every <see cref="Load"/> so hand edits apply
/// without restarting the app.
/// </summary>
public sealed class CompanyConfigService
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly SettingsService _settings;

    public CompanyConfigService(SettingsService settings)
    {
        _settings = settings;
        EnsureFile();
    }

    public string Path => AppPaths.CompanyConfigPath;

    /// <summary>Creates a template on first run, migrating the URL older versions kept in settings.json.</summary>
    public void EnsureFile()
    {
        try
        {
            if (File.Exists(Path))
            {
                AddMissingKeys();
                return;
            }

            var config = new CompanyConfig();
#pragma warning disable CS0618 // migration only
            var legacy = _settings.Current.CompanySiteUrl;
            if (legacy != null && Uri.TryCreate(legacy.Trim(), UriKind.Absolute, out var old))
            {
                config.Domain = old.GetLeftPart(UriPartial.Authority);
                config.LoginEndpoint = old.PathAndQuery;
            }
            _settings.Current.CompanySiteUrl = null;
#pragma warning restore CS0618
            File.WriteAllText(Path, JsonSerializer.Serialize(config, WriteOptions));
            _settings.Save();
        }
        catch (Exception ex)
        {
            Log.Write(ex, "CompanyConfig.Ensure");
        }
    }

    /// <summary>
    /// Rewrites an existing company.json with keys added by newer versions (with their defaults)
    /// so they are visible for hand editing. Values already in the file are kept.
    /// </summary>
    private void AddMissingKeys()
    {
        string json = File.ReadAllText(Path);
        using (var doc = JsonDocument.Parse(json, new JsonDocumentOptions
               { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }))
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            string[] keys = { "domain", "loginEndpoint", "checkLoginEndpoint", "checkAttendanceEndpoint", "attendanceReminder" };
            if (keys.All(k => root.TryGetProperty(k, out _))) return;
        }

        var config = JsonSerializer.Deserialize<CompanyConfig>(json, ReadOptions);
        if (config == null) return;
        File.WriteAllText(Path, JsonSerializer.Serialize(config, WriteOptions));
        Log.Write("company.json: added new keys");
    }

    /// <summary>Current config, or null with <paramref name="error"/> set when the file is missing or invalid.</summary>
    public CompanyConfig? Load(out string? error)
    {
        error = null;
        try
        {
            if (!File.Exists(Path))
            {
                error = "Chưa có file company.json";
                return null;
            }
            var config = JsonSerializer.Deserialize<CompanyConfig>(File.ReadAllText(Path), ReadOptions);
            if (config == null) error = "File company.json rỗng";
            return config;
        }
        catch (JsonException ex)
        {
            Log.Write(ex, "CompanyConfig.Load");
            error = $"company.json sai định dạng (dòng {ex.LineNumber + 1})";
            return null;
        }
        catch (Exception ex)
        {
            Log.Write(ex, "CompanyConfig.Load");
            error = $"Không đọc được company.json: {ex.Message}";
            return null;
        }
    }
}
