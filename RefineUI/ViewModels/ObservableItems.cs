using CommunityToolkit.Mvvm.ComponentModel;
using Refine.Core.Models;

namespace RefineUI.ViewModels;

public sealed partial class DownloadJobItem : ObservableObject
{
    public string Id { get; }
    public DownloadRequest Request { get; }

    [ObservableProperty] private string _title;
    [ObservableProperty] private string? _thumbnailUrl;
    [ObservableProperty] private string _siteName;
    [ObservableProperty] private string _formatLabel;
    [ObservableProperty] private DownloadState _state;
    [ObservableProperty] private double _percent;
    [ObservableProperty] private bool _isIndeterminate;
    [ObservableProperty] private string _statusText;
    [ObservableProperty] private string? _outputFilePath;
    [ObservableProperty] private string? _errorMessage;

    public bool IsActive => State is DownloadState.Queued or DownloadState.Downloading or DownloadState.PostProcessing;
    public bool CanRetry => State is DownloadState.Failed or DownloadState.Cancelled;
    public bool IsCompleted => State == DownloadState.Completed;
    public bool HasFile => !string.IsNullOrWhiteSpace(OutputFilePath) && File.Exists(OutputFilePath);

    public DownloadJobItem(DownloadJobSnapshot snap)
    {
        Id = snap.Id;
        Request = snap.Request;
        var fmt = MediaFormatOption.FromKind(snap.Request.Format);
        _title = snap.Title;
        _thumbnailUrl = snap.Request.ThumbnailUrl;
        _siteName = snap.Request.SiteName ?? "Web";
        _formatLabel = fmt.IsAudioOnly
            ? fmt.Extension.ToUpperInvariant()
            : $"{fmt.Extension.ToUpperInvariant()} {(snap.Request.Quality == VideoQualityOption.Best ? "Best" : $"{(int)snap.Request.Quality}p")}";
        _state = snap.State;
        _percent = snap.Percent;
        _isIndeterminate = snap.IsIndeterminate;
        _statusText = snap.StatusText;
        _outputFilePath = snap.OutputFilePath;
        _errorMessage = snap.ErrorMessage;
    }

    public void Apply(DownloadJobSnapshot snap)
    {
        Title = snap.Title;
        State = snap.State;
        Percent = snap.Percent;
        IsIndeterminate = snap.IsIndeterminate;
        StatusText = snap.StatusText;
        OutputFilePath = snap.OutputFilePath;
        ErrorMessage = snap.ErrorMessage;
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CanRetry));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(HasFile));
    }
}

public sealed partial class HistoryEntryItem : ObservableObject
{
    public HistoryEntry Entry { get; }
    public string Id => Entry.Id;
    public string Url => Entry.Url;
    public string Title => Entry.Title;
    public string? SiteName => Entry.SiteName;
    public string? ThumbnailUrl => Entry.ThumbnailUrl;
    public string? OutputFilePath => Entry.OutputFilePath;
    public string FormatLabel => Entry.FormatLabel;
    public DownloadState State => Entry.State;
    public long? FileSizeBytes => Entry.FileSizeBytes;
    public string TimestampText => Entry.CompletedAtUtc.ToLocalTime().ToString("g");
    public bool HasFile => !string.IsNullOrWhiteSpace(Entry.OutputFilePath) && File.Exists(Entry.OutputFilePath);

    public string DetailsText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(SiteName))
                parts.Add(SiteName);
            if (!string.IsNullOrWhiteSpace(FormatLabel))
                parts.Add(FormatLabel);
            if (FileSizeBytes is > 0 and var bytes)
                parts.Add(FormatBytes(bytes));
            parts.Add(TimestampText);
            return string.Join(" · ", parts);
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var idx = 0;
        while (size >= 1024 && idx < units.Length - 1)
        {
            size /= 1024;
            idx++;
        }
        return $"{size:0.#} {units[idx]}";
    }

    public HistoryEntryItem(HistoryEntry entry) => Entry = entry;
}

public sealed partial class PlaylistEntryItem : ObservableObject
{
    public PlaylistEntry Entry { get; }
    public int Index => Entry.Index;
    public string Title => Entry.Title;
    public string DurationText => Entry.DurationFormatted;

    [ObservableProperty] private bool _isSelected = true;

    public PlaylistEntryItem(PlaylistEntry entry) => Entry = entry;
}

public sealed partial class ToolStatusItem : ObservableObject
{
    public ToolKind Kind { get; }
    public string Name { get; }
    public bool Required { get; }

    [ObservableProperty] private bool _isInstalled;
    [ObservableProperty] private string _versionText;
    [ObservableProperty] private string _statusText;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _canRollback;

    public ToolStatusItem(ToolStatus status)
    {
        Kind = status.Kind;
        Name = status.Name;
        Required = status.Required;
        _isInstalled = status.IsInstalled;
        _versionText = string.IsNullOrWhiteSpace(status.Version) ? "Not installed" : status.Version;
        _statusText = status.StatusText;
        _canRollback = status.CanRollback;
    }

    public void Apply(ToolStatus status)
    {
        IsInstalled = status.IsInstalled;
        VersionText = string.IsNullOrWhiteSpace(status.Version) ? "Not installed" : status.Version;
        StatusText = status.StatusText;
        CanRollback = status.CanRollback;
    }
}
