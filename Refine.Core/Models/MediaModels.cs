namespace Refine.Core.Models;

public enum MediaFormatKind
{
    Mp4Compatible,
    Mp4Best,
    Mkv,
    Webm,
    Mp3,
    M4a,
    Flac,
    Wav,
    Opus
}

public sealed record MediaFormatOption(
    MediaFormatKind Kind,
    string DisplayName,
    string Extension,
    bool IsAudioOnly,
    string GroupLabel)
{
    public static readonly IReadOnlyList<MediaFormatOption> All =
    [
        new(MediaFormatKind.Mp4Compatible, "MP4 (H.264 — Compatible)", "mp4", false, "Video"),
        new(MediaFormatKind.Mp4Best,       "MP4 (Best Quality)",       "mp4", false, "Video"),
        new(MediaFormatKind.Mkv,           "MKV (Best Quality)",       "mkv", false, "Video"),
        new(MediaFormatKind.Webm,          "WebM (VP9 / Opus)",        "webm", false, "Video"),
        new(MediaFormatKind.Mp3,           "MP3 (Audio)",              "mp3", true, "Audio"),
        new(MediaFormatKind.M4a,           "M4A (AAC Audio)",          "m4a", true, "Audio"),
        new(MediaFormatKind.Flac,          "FLAC (Lossless Audio)",    "flac", true, "Audio"),
        new(MediaFormatKind.Wav,           "WAV (Uncompressed Audio)", "wav", true, "Audio"),
        new(MediaFormatKind.Opus,          "Opus (Audio)",             "opus", true, "Audio"),
    ];

    public static MediaFormatOption FromKind(MediaFormatKind kind) =>
        All.FirstOrDefault(f => f.Kind == kind) ?? All[0];

    public override string ToString() => DisplayName;
}

public enum VideoQualityOption
{
    Best = 0,
    Uhd4K = 2160,
    Qhd1440 = 1440,
    Fhd1080 = 1080,
    Hd720 = 720,
    Sd480 = 480,
    Sd360 = 360
}

public sealed record QualityPreset(VideoQualityOption Option, string DisplayName, int MaxResolution)
{
    public static readonly IReadOnlyList<QualityPreset> All =
    [
        new(VideoQualityOption.Best,    "Best Available", 0),
        new(VideoQualityOption.Uhd4K,   "4K (2160p)",     2160),
        new(VideoQualityOption.Qhd1440, "1440p (QHD)",    1440),
        new(VideoQualityOption.Fhd1080, "1080p (FHD)",    1080),
        new(VideoQualityOption.Hd720,   "720p (HD)",      720),
        new(VideoQualityOption.Sd480,   "480p",           480),
        new(VideoQualityOption.Sd360,   "360p",           360),
    ];

    public override string ToString() => DisplayName;
}

public sealed record DownloadExtras
{
    public bool EmbedThumbnail { get; init; } = true;
    public bool EmbedMetadata { get; init; } = true;
    public bool DownloadSubtitles { get; init; }
    public bool EmbedSubtitles { get; init; }
    public bool RemoveSponsorSegments { get; init; }
    public string? ClipStart { get; init; }
    public string? ClipEnd { get; init; }
    public bool HasClipRange => !string.IsNullOrWhiteSpace(ClipStart) || !string.IsNullOrWhiteSpace(ClipEnd);
}

public sealed record DownloadRequest
{
    public required string Url { get; init; }
    public required string OutputDirectory { get; init; }
    public MediaFormatKind Format { get; init; } = MediaFormatKind.Mp4Compatible;
    public VideoQualityOption Quality { get; init; } = VideoQualityOption.Fhd1080;
    public string FilenameTemplate { get; init; } = "%(title)s.%(ext)s";
    public DownloadExtras Extras { get; init; } = new();
    public string? TitleHint { get; init; }
    public string? ThumbnailUrl { get; init; }
    public string? SiteName { get; init; }
    public int[]? PlaylistIndices { get; init; }
}

public sealed record MediaInfo
{
    public required string Url { get; init; }
    public required string Title { get; init; }
    public string? Uploader { get; init; }
    public string? SiteName { get; init; }
    public string? ThumbnailUrl { get; init; }
    public TimeSpan? Duration { get; init; }
    public int? MaxResolution { get; init; }
    public IReadOnlyList<int> AvailableResolutions { get; init; } = [];
    public bool IsPlaylist { get; init; }
    public IReadOnlyList<PlaylistEntry> Entries { get; init; } = [];

    public string DurationFormatted => Duration is { } d
        ? d.TotalHours >= 1 ? d.ToString(@"h\:mm\:ss") : d.ToString(@"m\:ss")
        : string.Empty;
}

public sealed record PlaylistEntry(
    int Index,
    string Url,
    string Title,
    string? Uploader,
    TimeSpan? Duration,
    string? ThumbnailUrl)
{
    public string DurationFormatted => Duration is { } d
        ? d.TotalHours >= 1 ? d.ToString(@"h\:mm\:ss") : d.ToString(@"m\:ss")
        : string.Empty;
}
