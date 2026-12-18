using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Refine.Core.Models;

namespace Refine.Core.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly RefinePaths _paths;
    private readonly ILogger<SettingsService>? _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public AppSettings Current { get; private set; }

    public event Action<AppSettings>? SettingsChanged;

    public SettingsService(RefinePaths paths, ILogger<SettingsService>? logger = null)
    {
        _paths = paths;
        _logger = logger;
        Current = CreateDefaults();
    }

    public AppSettings CreateDefaults() => new()
    {
        SchemaVersion = AppSettings.CurrentSchemaVersion,
        DownloadFolder = _paths.DefaultDownloadFolder
    };

    public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_paths.SettingsPath))
            {
                Current = CreateDefaults();
                return Current;
            }

            var json = await File.ReadAllTextAsync(_paths.SettingsPath, ct).ConfigureAwait(false);
            var loaded = ParseAndMigrate(json);
            Current = Normalize(loaded);
            return Current;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load settings from {Path}; falling back to defaults.", _paths.SettingsPath);
            Current = CreateDefaults();
            return Current;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var normalized = Normalize(settings);
            Directory.CreateDirectory(Path.GetDirectoryName(_paths.SettingsPath)!);

            var tmpPath = _paths.SettingsPath + ".tmp";
            var json = JsonSerializer.Serialize(normalized, JsonOptions);
            await File.WriteAllTextAsync(tmpPath, json, ct).ConfigureAwait(false);
            File.Move(tmpPath, _paths.SettingsPath, overwrite: true);

            Current = normalized;
        }
        finally
        {
            _lock.Release();
        }

        SettingsChanged?.Invoke(Current);
    }

    public async Task UpdateAsync(Action<AppSettings> mutate, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        var copy = Clone(Current);
        mutate(copy);
        await SaveAsync(copy, ct).ConfigureAwait(false);
    }

    private AppSettings ParseAndMigrate(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        // Legacy v1 schema had only downloadFolder + copyToClipboard and no schemaVersion.
        if (!root.TryGetProperty("schemaVersion", out _))
        {
            var migrated = CreateDefaults();
            if (root.TryGetProperty("downloadFolder", out var df) &&
                df.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(df.GetString()))
            {
                migrated.DownloadFolder = df.GetString()!;
            }

            if (root.TryGetProperty("copyToClipboard", out var ctc) &&
                (ctc.ValueKind == JsonValueKind.True || ctc.ValueKind == JsonValueKind.False))
            {
                migrated.CopyToClipboardOnComplete = ctc.GetBoolean();
            }

            _logger?.LogInformation("Migrated legacy v1 settings to schema v{Version}.", AppSettings.CurrentSchemaVersion);
            return migrated;
        }

        return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? CreateDefaults();
    }

    private AppSettings Normalize(AppSettings s)
    {
        s.SchemaVersion = AppSettings.CurrentSchemaVersion;

        if (string.IsNullOrWhiteSpace(s.DownloadFolder))
            s.DownloadFolder = _paths.DefaultDownloadFolder;

        if (string.IsNullOrWhiteSpace(s.FilenameTemplate))
            s.FilenameTemplate = "%(title)s.%(ext)s";

        s.MaxConcurrentDownloads = Math.Clamp(s.MaxConcurrentDownloads, 1, 4);

        if (s.CookiesMode == CookiesMode.File &&
            (string.IsNullOrWhiteSpace(s.CookiesFilePath) || !File.Exists(s.CookiesFilePath)))
        {
            // Keep the configured path visible in UI, just don't break normal downloads.
        }

        return s;
    }

    private static AppSettings Clone(AppSettings source)
    {
        var json = JsonSerializer.Serialize(source, JsonOptions);
        return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
    }
}
