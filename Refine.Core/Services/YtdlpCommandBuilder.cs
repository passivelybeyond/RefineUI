using System.Text.RegularExpressions;
using Refine.Core.Models;

namespace Refine.Core.Services;

public static partial class YtdlpCommandBuilder
{
    public static IReadOnlyList<string> BuildDownloadArguments(
        DownloadRequest request,
        AppSettings settings,
        string ffmpegDirectory,
        string? denoPath)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(settings);

        if (!UrlHelper.IsValidHttpUrl(request.Url, out _))
            throw new ArgumentException("A valid http:// or https:// URL is required.", nameof(request));

        if (string.IsNullOrWhiteSpace(request.OutputDirectory))
            throw new ArgumentException("Output directory is required.", nameof(request));

        var template = SanitizeTemplate(
            string.IsNullOrWhiteSpace(request.FilenameTemplate)
                ? settings.FilenameTemplate
                : request.FilenameTemplate);

        var outputTemplate = Path.Combine(request.OutputDirectory, template);
        var formatInfo = MediaFormatOption.FromKind(request.Format);

        var args = new List<string>
        {
            "--no-config",
            "--no-colors",
            "--encoding", "utf-8",
            "--windows-filenames",
            "--continue",
            "--newline",
            "--no-quiet",
            "--progress",
            "--progress-template",
            $"download:{ProgressParser.ProgressPrefix}%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s|%(progress._total_bytes_str)s|%(progress._downloaded_bytes_str)s",
            "--print",
            $"after_move:{ProgressParser.FinalFilePrefix}%(filepath)s",
            "--retries", "10",
            "--fragment-retries", "10",
            "--retry-sleep", "3",
            "--socket-timeout", "30",
            "--ffmpeg-location", ffmpegDirectory,
            "-o", outputTemplate,
        };

        if (!string.IsNullOrWhiteSpace(denoPath) && File.Exists(denoPath))
        {
            args.Add("--js-runtimes");
            args.Add($"deno:{denoPath}");
        }

        // Playlist selection vs single video
        if (request.PlaylistIndices is { Length: > 0 } indices)
        {
            args.Add("--yes-playlist");
            args.Add("--playlist-items");
            args.Add(string.Join(",", indices.Where(i => i > 0).Distinct().Order()));
        }
        else
        {
            args.Add("--no-playlist");
        }

        // Format / quality selection
        if (formatInfo.IsAudioOnly)
        {
            args.Add("-x");
            args.Add("--audio-format");
            args.Add(formatInfo.Extension);
            if (request.Format is MediaFormatKind.Mp3 or MediaFormatKind.M4a or MediaFormatKind.Opus)
            {
                args.Add("--audio-quality");
                args.Add("0");
            }
        }
        else
        {
            var sortSpec = BuildVideoSortSpec(request.Format, request.Quality);
            if (!string.IsNullOrEmpty(sortSpec))
            {
                args.Add("-S");
                args.Add(sortSpec);
            }

            args.Add("--merge-output-format");
            args.Add(formatInfo.Extension);
        }

        // Extras
        var extras = request.Extras;
        if (extras.EmbedMetadata)
        {
            args.Add("--embed-metadata");
            if (!formatInfo.IsAudioOnly)
                args.Add("--embed-chapters");
        }

        if (extras.EmbedThumbnail && request.Format != MediaFormatKind.Wav)
        {
            args.Add("--embed-thumbnail");
            args.Add("--convert-thumbnails");
            args.Add("jpg");
        }

        if (extras.DownloadSubtitles && !formatInfo.IsAudioOnly)
        {
            args.Add("--write-subs");
            args.Add("--write-auto-subs");
            args.Add("--sub-langs");
            args.Add("en.*");
            args.Add("--sub-format");
            args.Add("srt/best");
            if (extras.EmbedSubtitles)
                args.Add("--embed-subs");
        }

        if (extras.RemoveSponsorSegments)
        {
            args.Add("--sponsorblock-remove");
            args.Add("sponsor");
        }

        if (extras.HasClipRange)
        {
            var start = NormalizeTimestamp(extras.ClipStart);
            var end = NormalizeTimestamp(extras.ClipEnd);
            if (start is not null || end is not null)
            {
                args.Add("--download-sections");
                args.Add($"*{start ?? "0"}-{end ?? "inf"}");
                args.Add("--force-keyframes-at-cuts");
            }
        }

        AppendCookieArgs(args, settings);

        // Terminate option parsing before passing the URL.
        args.Add("--");
        args.Add(request.Url.Trim());

        return args;
    }

    public static IReadOnlyList<string> BuildMetadataArguments(
        string url,
        AppSettings settings,
        string? denoPath,
        bool fetchPlaylist)
    {
        if (!UrlHelper.IsValidHttpUrl(url, out _))
            throw new ArgumentException("A valid http:// or https:// URL is required.", nameof(url));

        var args = new List<string>
        {
            "--no-config",
            "--no-colors",
            "--encoding", "utf-8",
            "--dump-single-json",
            "--no-download",
            "--socket-timeout", "20",
        };

        if (!string.IsNullOrWhiteSpace(denoPath) && File.Exists(denoPath))
        {
            args.Add("--js-runtimes");
            args.Add($"deno:{denoPath}");
        }

        if (fetchPlaylist)
            args.Add("--flat-playlist");
        else
            args.Add("--no-playlist");

        AppendCookieArgs(args, settings);

        args.Add("--");
        args.Add(url.Trim());
        return args;
    }

    public static string BuildVideoSortSpec(MediaFormatKind format, VideoQualityOption quality)
    {
        var parts = new List<string>();

        // yt-dlp's "res" compares the SMALLER dimension, so res:1080 keeps both
        // landscape 1920x1080 and vertical/portrait 1080x1920 (TikTok/Shorts/Reels)!
        if (quality != VideoQualityOption.Best)
            parts.Add($"res:{(int)quality}");

        switch (format)
        {
            case MediaFormatKind.Mp4Compatible:
                parts.Add("vcodec:h264");
                parts.Add("acodec:m4a");
                break;
            case MediaFormatKind.Webm:
                parts.Add("ext:webm:opus");
                break;
            case MediaFormatKind.Mp4Best:
                parts.Add("ext:mp4:m4a");
                break;
        }

        return string.Join(",", parts);
    }

    public static string SanitizeTemplate(string template)
    {
        var cleaned = template.Trim().Replace("\r", "").Replace("\n", "");
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned.Contains("..", StringComparison.Ordinal))
            return "%(title)s.%(ext)s";

        if (Path.IsPathRooted(cleaned))
            cleaned = Path.GetFileName(cleaned);

        if (string.IsNullOrWhiteSpace(cleaned))
            return "%(title)s.%(ext)s";

        return cleaned;
    }

    public static string? NormalizeTimestamp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var trimmed = raw.Trim();
        return TimestampRegex().IsMatch(trimmed) ? trimmed : null;
    }

    private static void AppendCookieArgs(List<string> args, AppSettings settings)
    {
        switch (settings.CookiesMode)
        {
            case CookiesMode.File when !string.IsNullOrWhiteSpace(settings.CookiesFilePath) && File.Exists(settings.CookiesFilePath):
                args.Add("--cookies");
                args.Add(settings.CookiesFilePath);
                break;
            case CookiesMode.Firefox:
                args.Add("--cookies-from-browser");
                args.Add("firefox");
                break;
        }
    }

    [GeneratedRegex(@"^\d{1,3}(:\d{1,2}){0,2}(\.\d{1,3})?$", RegexOptions.CultureInvariant)]
    private static partial Regex TimestampRegex();
}
