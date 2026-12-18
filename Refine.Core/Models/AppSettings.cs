namespace Refine.Core.Models;

public enum AppThemePreference
{
    System,
    Dark,
    Light
}

public enum YtDlpChannel
{
    Stable,
    Nightly
}

public enum CookiesMode
{
    None,
    File,
    Firefox
}

public sealed record FilenamePreset(string Label, string Template)
{
    public static readonly IReadOnlyList<FilenamePreset> All =
    [
        new("Title",                 "%(title)s.%(ext)s"),
        new("Title [ID]",            "%(title)s [%(id)s].%(ext)s"),
        new("Channel - Title",       "%(uploader)s - %(title)s.%(ext)s"),
        new("Date - Channel - Title","%(upload_date)s - %(uploader)s - %(title)s.%(ext)s"),
    ];

    public override string ToString() => Label;
}

public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string DownloadFolder { get; set; } = string.Empty;
    public string FilenameTemplate { get; set; } = "%(title)s.%(ext)s";
    public bool CopyToClipboardOnComplete { get; set; } = true;
    public bool AutoDetectClipboardUrl { get; set; }
    public MediaFormatKind DefaultFormat { get; set; } = MediaFormatKind.Mp4Compatible;
    public VideoQualityOption DefaultQuality { get; set; } = VideoQualityOption.Fhd1080;
    public VideoEncoderKind DefaultEncoder { get; set; } = VideoEncoderKind.Original;
    public bool PreferGpuEncoding { get; set; } = true;
    public int MaxConcurrentDownloads { get; set; } = 2;
    public AppThemePreference Theme { get; set; } = AppThemePreference.Dark;
    public YtDlpChannel YtDlpChannel { get; set; } = YtDlpChannel.Stable;
    public CookiesMode CookiesMode { get; set; } = CookiesMode.None;
    public string? CookiesFilePath { get; set; }
    public bool MinimizeToTray { get; set; }
    public bool ShowNotifications { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public bool AutoUpdateTools { get; set; } = true;
    public DateTimeOffset? LastAppUpdateCheckUtc { get; set; }
    public DateTimeOffset? LastToolUpdateCheckUtc { get; set; }
    public string? LastUpdateEtag { get; set; }
}
