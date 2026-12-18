namespace Refine.Core.Models;

public enum DownloadState
{
    Queued,
    Downloading,
    PostProcessing,
    Completed,
    Failed,
    Cancelled
}

public enum ToolKind
{
    YtDlp,
    Ffmpeg,
    Deno
}

public sealed record DownloadProgressUpdate
{
    public double Percent { get; init; }
    public string Phase { get; init; } = "Downloading";
    public string? Speed { get; init; }
    public string? Eta { get; init; }
    public string? TotalSize { get; init; }
    public string? DownloadedSize { get; init; }
    public bool IsIndeterminate { get; init; }
}

public sealed record ToolStatus(
    ToolKind Kind,
    string Name,
    bool IsInstalled,
    string? Version,
    string ExecutablePath,
    bool Required,
    string StatusText,
    bool CanRollback = false);

public sealed record ToolSetupProgress(
    ToolKind Kind,
    string ToolName,
    string Status,
    int? Percent = null,
    bool IsError = false);

public sealed record HistoryEntry
{
    public required string Id { get; init; }
    public required string Url { get; init; }
    public required string Title { get; init; }
    public string? SiteName { get; init; }
    public string? ThumbnailUrl { get; init; }
    public string? OutputFilePath { get; init; }
    public required string FormatLabel { get; init; }
    public MediaFormatKind Format { get; init; }
    public VideoQualityOption Quality { get; init; }
    public DownloadState State { get; init; }
    public string? ErrorMessage { get; init; }
    public DateTimeOffset CompletedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public long? FileSizeBytes { get; init; }
}

public sealed record DownloadJobSnapshot
{
    public required string Id { get; init; }
    public required DownloadRequest Request { get; init; }
    public required string Title { get; init; }
    public DownloadState State { get; init; }
    public double Percent { get; init; }
    public bool IsIndeterminate { get; init; }
    public string StatusText { get; init; } = "Queued";
    public string? Speed { get; init; }
    public string? Eta { get; init; }
    public string? OutputFilePath { get; init; }
    public string? ErrorMessage { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
