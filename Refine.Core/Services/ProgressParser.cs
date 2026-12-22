using System.Globalization;
using System.Text.RegularExpressions;
using Refine.Core.Models;

namespace Refine.Core.Services;

public static partial class ProgressParser
{
    public const string ProgressPrefix = "REFINE_PROG|";
    public const string FinalFilePrefix = "REFINE_FILE|";

    public static bool TryParseOutputFile(string line, out string filePath)
    {
        filePath = string.Empty;
        if (string.IsNullOrEmpty(line))
            return false;

        if (line.StartsWith(FinalFilePrefix, StringComparison.Ordinal))
        {
            var candidate = line[FinalFilePrefix.Length..].Trim().Trim('"');
            if (!string.IsNullOrWhiteSpace(candidate) && !string.Equals(candidate, "NA", StringComparison.OrdinalIgnoreCase))
            {
                filePath = candidate;
                return true;
            }
        }

        const string alreadyMarker = " has already been downloaded";
        if (line.StartsWith("[download] ", StringComparison.Ordinal) &&
            line.EndsWith(alreadyMarker, StringComparison.Ordinal))
        {
            var candidate = line["[download] ".Length..^alreadyMarker.Length].Trim().Trim('"');
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                filePath = candidate;
                return true;
            }
        }

        return false;
    }

    public static bool TryParseProgress(string line, out DownloadProgressUpdate update)
    {
        update = null!;
        if (string.IsNullOrWhiteSpace(line))
            return false;

        if (line.StartsWith(ProgressPrefix, StringComparison.Ordinal))
            return TryParseStructuredProgress(line[ProgressPrefix.Length..], out update);

        // Post-processing phases
        if (line.StartsWith("[Merger]", StringComparison.Ordinal))
        {
            update = new DownloadProgressUpdate { Percent = 99, Phase = "Merging audio & video...", IsIndeterminate = true };
            return true;
        }
        if (line.StartsWith("[ExtractAudio]", StringComparison.Ordinal))
        {
            update = new DownloadProgressUpdate { Percent = 99, Phase = "Extracting audio...", IsIndeterminate = true };
            return true;
        }
        if (line.StartsWith("[VideoConvertor]", StringComparison.Ordinal) || line.StartsWith("[VideoRemuxer]", StringComparison.Ordinal))
        {
            update = new DownloadProgressUpdate { Percent = 99, Phase = "Processing video...", IsIndeterminate = true };
            return true;
        }
        if (line.StartsWith("[EmbedThumbnail]", StringComparison.Ordinal))
        {
            update = new DownloadProgressUpdate { Percent = 99, Phase = "Embedding thumbnail...", IsIndeterminate = true };
            return true;
        }
        if (line.StartsWith("[EmbedSubtitle]", StringComparison.Ordinal))
        {
            update = new DownloadProgressUpdate { Percent = 99, Phase = "Embedding subtitles...", IsIndeterminate = true };
            return true;
        }
        if (line.StartsWith("[Metadata]", StringComparison.Ordinal))
        {
            update = new DownloadProgressUpdate { Percent = 99, Phase = "Writing metadata...", IsIndeterminate = true };
            return true;
        }
        if (line.StartsWith("[SponsorBlock]", StringComparison.Ordinal) || line.StartsWith("[ModifyChapters]", StringComparison.Ordinal))
        {
            update = new DownloadProgressUpdate { Percent = 99, Phase = "Removing sponsor segments...", IsIndeterminate = true };
            return true;
        }

        // Fallback parser for classic "[download]  42.3% of  100.00MiB at  12.34MiB/s ETA 00:05"
        if (line.StartsWith("[download]", StringComparison.Ordinal))
        {
            var match = ClassicProgressRegex().Match(line);
            if (match.Success &&
                double.TryParse(match.Groups["pct"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
            {
                var etaRaw = match.Groups["eta"].Success ? CleanField(match.Groups["eta"].Value) : null;
                var speedRaw = match.Groups["speed"].Success ? CleanField(match.Groups["speed"].Value) : null;
                var sizeRaw = match.Groups["size"].Success ? CleanField(match.Groups["size"].Value) : null;

                update = new DownloadProgressUpdate
                {
                    Percent = Math.Clamp(pct, 0, 100),
                    Phase = "Downloading",
                    Speed = speedRaw,
                    Eta = etaRaw,
                    TotalSize = sizeRaw,
                    IsIndeterminate = false
                };
                return true;
            }
        }

        return false;
    }

    private static bool TryParseStructuredProgress(string payload, out DownloadProgressUpdate update)
    {
        update = null!;
        var parts = payload.Split('|');
        if (parts.Length < 5)
            return false;

        var pctText = parts[0].Trim().TrimEnd('%').Trim();
        if (!double.TryParse(pctText, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
            return false;

        update = new DownloadProgressUpdate
        {
            Percent = Math.Clamp(pct, 0, 100),
            Phase = "Downloading",
            Speed = CleanField(parts[1]),
            Eta = CleanField(parts[2]),
            TotalSize = CleanField(parts[3]),
            DownloadedSize = CleanField(parts[4]),
            IsIndeterminate = false
        };
        return true;
    }

    private static string? CleanField(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        if (trimmed.Equals("NA", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Unknown B/s", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Unknown ETA", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return trimmed;
    }

    [GeneratedRegex(
        @"\[download\]\s+(?<pct>\d+(?:\.\d+)?)%(?:\s+of\s+~?(?<size>\S+))?(?:\s+at\s+(?<speed>.+?))?(?:\s+ETA\s+(?<eta>\S+))?\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ClassicProgressRegex();
}
