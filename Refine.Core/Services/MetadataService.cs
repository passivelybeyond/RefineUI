using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Refine.Core.Models;

namespace Refine.Core.Services;

public sealed class MetadataService
{
    private readonly RefinePaths _paths;
    private readonly SettingsService _settings;
    private readonly ProcessJobObject _jobObject;
    private readonly ILogger<MetadataService>? _logger;

    public MetadataService(
        RefinePaths paths,
        SettingsService settings,
        ProcessJobObject jobObject,
        ILogger<MetadataService>? logger = null)
    {
        _paths = paths;
        _settings = settings;
        _jobObject = jobObject;
        _logger = logger;
    }

    public async Task<MediaInfo> FetchInfoAsync(
        string url,
        bool fetchPlaylist = false,
        CancellationToken ct = default)
    {
        if (!File.Exists(_paths.YtDlpPath))
            throw new InvalidOperationException("yt-dlp is not installed yet.");

        var args = YtdlpCommandBuilder.BuildMetadataArguments(
            url,
            _settings.Current,
            File.Exists(_paths.DenoPath) ? _paths.DenoPath : null,
            fetchPlaylist);

        var psi = new ProcessStartInfo(_paths.YtDlpPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start yt-dlp for metadata lookup.");

        _jobObject.TryAssignProcess(process);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(35));

        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            {
                var detail = ExtractFriendlyError(stderr) ?? $"yt-dlp exited with code {process.ExitCode}.";
                throw new InvalidOperationException(detail);
            }

            return ParseMetadataJson(url, stdout);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }
    }

    public static MediaInfo ParseMetadataJson(string originalUrl, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var type = root.TryGetProperty("_type", out var tEl) ? tEl.GetString() : null;
        var extractor = root.TryGetProperty("extractor_key", out var ekEl) ? ekEl.GetString()
            : root.TryGetProperty("extractor", out var exEl) ? exEl.GetString() : null;
        var siteName = UrlHelper.GetDisplaySiteName(originalUrl, extractor);
        var title = root.TryGetProperty("title", out var titleEl) && !string.IsNullOrWhiteSpace(titleEl.GetString())
            ? titleEl.GetString()!
            : "Untitled";
        var uploader = root.TryGetProperty("uploader", out var upEl) ? upEl.GetString()
            : root.TryGetProperty("channel", out var chEl) ? chEl.GetString() : null;

        if (string.Equals(type, "playlist", StringComparison.OrdinalIgnoreCase) &&
            root.TryGetProperty("entries", out var entriesEl) &&
            entriesEl.ValueKind == JsonValueKind.Array)
        {
            var entries = new List<PlaylistEntry>();
            var idx = 1;
            foreach (var item in entriesEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var entryTitle = item.TryGetProperty("title", out var et) ? et.GetString() ?? $"Item {idx}" : $"Item {idx}";
                var entryUrl = item.TryGetProperty("url", out var eu) ? eu.GetString()
                    : item.TryGetProperty("webpage_url", out var ew) ? ew.GetString() : null;
                if (string.IsNullOrWhiteSpace(entryUrl)) continue;
                if (!entryUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                    siteName.Equals("YouTube", StringComparison.OrdinalIgnoreCase))
                {
                    entryUrl = $"https://www.youtube.com/watch?v={entryUrl}";
                }

                var entryUploader = item.TryGetProperty("uploader", out var eUp) ? eUp.GetString() : uploader;
                var entryDur = ReadDuration(item);
                var entryThumb = PickBestThumbnail(item);
                entries.Add(new PlaylistEntry(idx, entryUrl, entryTitle, entryUploader, entryDur, entryThumb));
                idx++;
            }

            return new MediaInfo
            {
                Url = originalUrl,
                Title = title,
                Uploader = uploader,
                SiteName = siteName,
                ThumbnailUrl = PickBestThumbnail(root) ?? entries.FirstOrDefault()?.ThumbnailUrl,
                IsPlaylist = true,
                Entries = entries
            };
        }

        var resolutions = new SortedSet<int>();
        if (root.TryGetProperty("formats", out var fmtsEl) && fmtsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in fmtsEl.EnumerateArray())
            {
                var vcodec = f.TryGetProperty("vcodec", out var vcEl) ? vcEl.GetString() : null;
                if (string.Equals(vcodec, "none", StringComparison.OrdinalIgnoreCase))
                    continue;

                var w = f.TryGetProperty("width", out var wEl) && wEl.TryGetInt32(out var wi) ? wi : 0;
                var h = f.TryGetProperty("height", out var hEl) && hEl.TryGetInt32(out var hi) ? hi : 0;
                var shortSide = (w > 0 && h > 0) ? Math.Min(w, h) : Math.Max(w, h);
                if (shortSide >= 144)
                    resolutions.Add(shortSide);
            }
        }

        return new MediaInfo
        {
            Url = originalUrl,
            Title = title,
            Uploader = uploader,
            SiteName = siteName,
            ThumbnailUrl = PickBestThumbnail(root),
            Duration = ReadDuration(root),
            MaxResolution = resolutions.Count > 0 ? resolutions.Max : null,
            AvailableResolutions = resolutions.Reverse().ToList(),
            IsPlaylist = false
        };
    }

    public static string? ExtractFriendlyError(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr))
            return null;

        var lines = stderr.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var errLine = lines.LastOrDefault(l => l.Contains("ERROR:", StringComparison.OrdinalIgnoreCase));
        if (errLine is not null)
        {
            var idx = errLine.IndexOf("ERROR:", StringComparison.OrdinalIgnoreCase);
            return errLine[(idx + 6)..].Trim();
        }

        return lines.LastOrDefault()?.Trim();
    }

    private static TimeSpan? ReadDuration(JsonElement el)
    {
        if (el.TryGetProperty("duration", out var dEl) && dEl.TryGetDouble(out var secs) && secs >= 0)
            return TimeSpan.FromSeconds(secs);
        return null;
    }

    private static string? PickBestThumbnail(JsonElement el)
    {
        if (el.TryGetProperty("thumbnail", out var tEl) && !string.IsNullOrWhiteSpace(tEl.GetString()))
            return tEl.GetString();

        if (el.TryGetProperty("thumbnails", out var listEl) && listEl.ValueKind == JsonValueKind.Array)
        {
            string? best = null;
            var bestArea = -1;
            foreach (var th in listEl.EnumerateArray())
            {
                var u = th.TryGetProperty("url", out var uEl) ? uEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(u)) continue;
                var w = th.TryGetProperty("width", out var wEl) && wEl.TryGetInt32(out var wi) ? wi : 0;
                var h = th.TryGetProperty("height", out var hEl) && hEl.TryGetInt32(out var hi) ? hi : 0;
                var area = w * h;
                if (area >= bestArea)
                {
                    bestArea = area;
                    best = u;
                }
            }
            return best;
        }

        return null;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch { }
    }
}
