using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Refine.Core.Models;

namespace Refine.Core.Services;

public sealed class HistoryService
{
    public const int MaxEntries = 500;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly RefinePaths _paths;
    private readonly ILogger<HistoryService>? _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<HistoryEntry> _entries = [];

    public event Action? HistoryChanged;

    public HistoryService(RefinePaths paths, ILogger<HistoryService>? logger = null)
    {
        _paths = paths;
        _logger = logger;
    }

    public async Task<IReadOnlyList<HistoryEntry>> LoadAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_paths.HistoryPath))
            {
                _entries = [];
                return _entries.ToList();
            }

            var json = await File.ReadAllTextAsync(_paths.HistoryPath, ct).ConfigureAwait(false);
            _entries = JsonSerializer.Deserialize<List<HistoryEntry>>(json, JsonOptions) ?? [];
            return _entries.ToList();
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load history from {Path}; resetting.", _paths.HistoryPath);
            _entries = [];
            return [];
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task AddAsync(HistoryEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _entries.RemoveAll(e => e.Id == entry.Id);
            _entries.Insert(0, entry);
            if (_entries.Count > MaxEntries)
                _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);

            await SaveUnsafeAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }

        HistoryChanged?.Invoke();
    }

    public async Task RemoveAsync(string id, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_entries.RemoveAll(e => e.Id == id) > 0)
                await SaveUnsafeAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }

        HistoryChanged?.Invoke();
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _entries.Clear();
            await SaveUnsafeAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }

        HistoryChanged?.Invoke();
    }

    public IReadOnlyList<HistoryEntry> GetSnapshot()
    {
        _lock.Wait();
        try
        {
            return _entries.ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task SaveUnsafeAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.HistoryPath)!);
        var tmp = _paths.HistoryPath + ".tmp";
        var json = JsonSerializer.Serialize(_entries, JsonOptions);
        await File.WriteAllTextAsync(tmp, json, ct).ConfigureAwait(false);
        File.Move(tmp, _paths.HistoryPath, overwrite: true);
    }
}
