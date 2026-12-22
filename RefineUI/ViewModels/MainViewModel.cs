using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Shell;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Refine.Core;
using Refine.Core.Models;
using Refine.Core.Services;
using RefineUI.Services;

namespace RefineUI.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly RefinePaths _paths;
    private readonly SettingsService _settingsService;
    private readonly HistoryService _historyService;
    private readonly ToolManager _toolManager;
    private readonly MetadataService _metadataService;
    private readonly DownloadQueueService _queueService;
    private readonly UpdateService _updateService;
    private readonly TrayService _trayService;
    private readonly ILogger<MainViewModel> _logger;

    private CancellationTokenSource? _previewCts;
    private CancellationTokenSource? _debounceCts;
    private List<HistoryEntry> _allHistory = [];
    private bool _isLoadingSettings;
    private bool _toolStatusesLoaded;
    private string? _lastClipboardUrl;
    private System.Windows.Threading.DispatcherTimer? _clipboardTimer;
    private System.Windows.Threading.DispatcherTimer? _toastTimer;

    public IReadOnlyList<MediaFormatOption> FormatOptions { get; } = MediaFormatOption.All;
    public IReadOnlyList<QualityPreset> QualityOptions { get; } = QualityPreset.All;
    public IReadOnlyList<VideoEncoderOption> EncoderOptions { get; } = VideoEncoderOption.All;
    public IReadOnlyList<FilenamePreset> FilenamePresets { get; } = FilenamePreset.All;
    public IReadOnlyList<AppThemePreference> ThemeOptions { get; } = Enum.GetValues<AppThemePreference>();
    public IReadOnlyList<YtDlpChannel> ChannelOptions { get; } = Enum.GetValues<YtDlpChannel>();
    public IReadOnlyList<CookiesMode> CookiesModeOptions { get; } = Enum.GetValues<CookiesMode>();
    public IReadOnlyList<int> ConcurrencyOptions { get; } = [1, 2, 3, 4];

    public ObservableCollection<DownloadJobItem> QueueItems { get; } = [];
    public ObservableCollection<HistoryEntryItem> HistoryItems { get; } = [];
    public ObservableCollection<PlaylistEntryItem> PlaylistEntries { get; } = [];
    public ObservableCollection<ToolStatusItem> ToolStatuses { get; } = [];

    public string AppVersionText => $"v{UpdateService.GetCurrentVersionString()}";
    public string LogsDirectory => _paths.LogsDir;

    // Navigation & taskbar progress
    [ObservableProperty] private string _activeTab = "Download";
    [ObservableProperty] private int _activeDownloadCount;
    [ObservableProperty] private TaskbarItemProgressState _taskbarProgressState = TaskbarItemProgressState.None;
    [ObservableProperty] private double _taskbarProgressValue;

    // Setup / tools banner
    [ObservableProperty] private bool _toolsReady;
    [ObservableProperty] private bool _showSetupBanner;
    [ObservableProperty] private string _setupStatusText = "Checking required tools...";
    [ObservableProperty] private double _setupProgress;
    [ObservableProperty] private bool _setupIndeterminate = true;
    [ObservableProperty] private bool _setupFailed;

    // App update banner
    [ObservableProperty] private bool _showUpdateBanner;
    [ObservableProperty] private string _updateBannerText = string.Empty;
    [ObservableProperty] private bool _isUpdateReady;
    [ObservableProperty] private bool _hasUpdateAction;
    [ObservableProperty] private string _updateActionLabel = "Restart to Update";
    [ObservableProperty] private string? _portableReleaseUrl;
    [ObservableProperty] private string _appUpdateStatusText = "Not checked yet.";
    [ObservableProperty] private bool _isCheckingAppUpdate;
    [ObservableProperty] private bool _isPortableBuild;

    // Download view state
    [ObservableProperty] private string _urlText = string.Empty;
    [ObservableProperty] private string? _urlValidationMessage;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyPreview))]
    [NotifyPropertyChangedFor(nameof(ShowLoadedPreview))]
    private bool _isFetchingPreview;
    [ObservableProperty] private MediaInfo? _currentMedia;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyPreview))]
    [NotifyPropertyChangedFor(nameof(ShowLoadedPreview))]
    private string? _previewTitle;

    public bool ShowEmptyPreview => !IsFetchingPreview && string.IsNullOrWhiteSpace(PreviewTitle);
    public bool ShowLoadedPreview => !IsFetchingPreview && !string.IsNullOrWhiteSpace(PreviewTitle);
    [ObservableProperty] private string? _previewSubtitle;
    [ObservableProperty] private string? _previewSiteBadge;
    [ObservableProperty] private string? _previewDurationBadge;
    [ObservableProperty] private string? _previewResolutionBadge;
    [ObservableProperty] private string? _previewThumbnailUrl;
    [ObservableProperty] private bool _isPlaylistPreview;

    [ObservableProperty] private MediaFormatOption _selectedFormat = MediaFormatOption.All[0];
    [ObservableProperty] private QualityPreset _selectedQuality = QualityPreset.All[3]; // 1080p
    [ObservableProperty] private VideoEncoderOption _selectedEncoder = VideoEncoderOption.All[0];
    [ObservableProperty] private bool _preferGpuEncoding = true;
    [ObservableProperty] private bool _isQualityEnabled = true;

    // Extras / clip
    [ObservableProperty] private bool _embedThumbnail = true;
    [ObservableProperty] private bool _embedMetadata = true;
    [ObservableProperty] private bool _downloadSubtitles;
    [ObservableProperty] private bool _embedSubtitles;
    [ObservableProperty] private bool _removeSponsorSegments;
    [ObservableProperty] private string _clipStart = string.Empty;
    [ObservableProperty] private string _clipEnd = string.Empty;

    // Active download strip on Download tab
    [ObservableProperty] private DownloadJobItem? _latestJob;
    [ObservableProperty] private string? _toastMessage;
    [ObservableProperty] private bool _isToastVisible;

    // History filter
    [ObservableProperty] private string _historySearch = string.Empty;

    // Settings bindings
    [ObservableProperty] private string _downloadFolder = string.Empty;
    [ObservableProperty] private string _filenameTemplate = "%(title)s.%(ext)s";
    [ObservableProperty] private FilenamePreset? _selectedFilenamePreset;
    [ObservableProperty] private bool _copyToClipboardOnComplete = true;
    [ObservableProperty] private bool _autoDetectClipboardUrl;
    [ObservableProperty] private MediaFormatOption _defaultFormat = MediaFormatOption.All[0];
    [ObservableProperty] private QualityPreset _defaultQuality = QualityPreset.All[3];
    [ObservableProperty] private VideoEncoderOption _defaultEncoder = VideoEncoderOption.All[0];
    [ObservableProperty] private int _maxConcurrentDownloads = 2;
    [ObservableProperty] private AppThemePreference _selectedTheme = AppThemePreference.Dark;
    [ObservableProperty] private YtDlpChannel _selectedYtDlpChannel = YtDlpChannel.Stable;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCookiesFileMode))]
    private CookiesMode _selectedCookiesMode = CookiesMode.None;
    public bool IsCookiesFileMode => SelectedCookiesMode == CookiesMode.File;
    [ObservableProperty] private string _cookiesFilePath = string.Empty;
    [ObservableProperty] private bool _minimizeToTray;
    [ObservableProperty] private bool _showNotifications = true;
    [ObservableProperty] private bool _autoCheckUpdates = true;
    [ObservableProperty] private bool _autoUpdateTools = true;

    public bool MinimizeToTraySetting => MinimizeToTray;

    public MainViewModel(
        RefinePaths paths,
        SettingsService settingsService,
        HistoryService historyService,
        ToolManager toolManager,
        MetadataService metadataService,
        DownloadQueueService queueService,
        UpdateService updateService,
        TrayService trayService,
        ILogger<MainViewModel> logger)
    {
        _paths = paths;
        _settingsService = settingsService;
        _historyService = historyService;
        _toolManager = toolManager;
        _metadataService = metadataService;
        _queueService = queueService;
        _updateService = updateService;
        _trayService = trayService;
        _logger = logger;

        _queueService.JobUpdated += OnJobUpdated;
        _queueService.JobFinished += OnJobFinished;
        _historyService.HistoryChanged += () => RunOnUi(RefreshHistoryView);
        _updateService.StatusChanged += OnUpdateStatusChanged;
        _updateService.UpdateReady += OnUpdateReady;
        _updateService.PortableUpdateAvailable += OnPortableUpdateAvailable;
    }

    public void SetInitialToolsReady(bool ready) => ToolsReady = ready;

    public async Task InitializeAsync()
    {
        ApplyLoadedSettings(_settingsService.Current);
        _allHistory = (await Task.Run(() => _historyService.LoadAsync())).ToList();
        RefreshHistoryView();
        ConfigureClipboardWatcher(AutoDetectClipboardUrl);

        await EnsureToolsAsync();

        // Delay background update checks slightly so startup CPU/network stay free.
        _ = Task.Run(async () =>
        {
            await Task.Delay(2000).ConfigureAwait(false);
            await RunBackgroundUpdateChecksAsync().ConfigureAwait(false);
        });
    }

    partial void OnActiveTabChanged(string value)
    {
        if (string.Equals(value, "Settings", StringComparison.OrdinalIgnoreCase) && !_toolStatusesLoaded)
        {
            _toolStatusesLoaded = true;
            IsPortableBuild = !_updateService.IsInstalledViaVelopack;
            _ = RefreshToolStatusesAsync();
        }
    }

    private async Task EnsureToolsAsync()
    {
        if (_toolManager.AreRequiredToolsInstalled)
        {
            ToolsReady = true;
            ShowSetupBanner = false;
            SetupFailed = false;
            return;
        }

        ShowSetupBanner = true;
        SetupFailed = false;
        SetupIndeterminate = true;
        SetupStatusText = "Setting up media tools (yt-dlp, FFmpeg, Deno)...";

        var progress = new Progress<ToolSetupProgress>(p => RunOnUi(() =>
        {
            SetupStatusText = $"{p.ToolName}: {p.Status}";
            if (p.Percent is { } pct)
            {
                SetupIndeterminate = false;
                SetupProgress = pct;
            }
            else
            {
                SetupIndeterminate = true;
            }
        }));

        var ok = await _toolManager.EnsureAllToolsAsync(progress);
        ToolsReady = ok;
        SetupIndeterminate = false;

        if (ok)
        {
            ShowSetupBanner = false;
            SetupFailed = false;
            await RefreshToolStatusesAsync();
        }
        else
        {
            SetupFailed = true;
            SetupStatusText = "Setup failed. Check your connection and retry.";
        }
    }

    private async Task RunBackgroundUpdateChecksAsync()
    {
        try
        {
            var isPortable = !_updateService.IsInstalledViaVelopack;
            RunOnUi(() => IsPortableBuild = isPortable);
            var appResult = await _updateService.CheckAndDownloadAsync(force: false);
            RunOnUi(() => AppUpdateStatusText = appResult);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Background app update check failed.");
        }

        try
        {
            if (ToolsReady)
            {
                var updated = await _toolManager.CheckAndUpdateYtDlpIfDueAsync();
                if (updated)
                {
                    RunOnUi(() => ShowTransientToast("yt-dlp updated automatically."));
                    if (_toolStatusesLoaded)
                        await RefreshToolStatusesAsync();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Background yt-dlp update failed.");
        }
    }

    private void ApplyLoadedSettings(AppSettings s)
    {
        _isLoadingSettings = true;
        try
        {
            DownloadFolder = s.DownloadFolder;
            FilenameTemplate = s.FilenameTemplate;
            SelectedFilenamePreset = FilenamePresets.FirstOrDefault(p => p.Template == s.FilenameTemplate);
            CopyToClipboardOnComplete = s.CopyToClipboardOnComplete;
            AutoDetectClipboardUrl = s.AutoDetectClipboardUrl;

            DefaultFormat = MediaFormatOption.FromKind(s.DefaultFormat);
            DefaultQuality = QualityOptions.FirstOrDefault(q => q.Option == s.DefaultQuality) ?? QualityOptions[3];
            DefaultEncoder = VideoEncoderOption.FromKind(s.DefaultEncoder);
            PreferGpuEncoding = s.PreferGpuEncoding;
            SelectedFormat = DefaultFormat;
            SelectedQuality = DefaultQuality;
            SelectedEncoder = DefaultEncoder;
            IsQualityEnabled = !SelectedFormat.IsAudioOnly;

            MaxConcurrentDownloads = s.MaxConcurrentDownloads;
            SelectedTheme = s.Theme;
            SelectedYtDlpChannel = s.YtDlpChannel;
            SelectedCookiesMode = s.CookiesMode;
            CookiesFilePath = s.CookiesFilePath ?? string.Empty;
            MinimizeToTray = s.MinimizeToTray;
            ShowNotifications = s.ShowNotifications;
            AutoCheckUpdates = s.AutoCheckUpdates;
            AutoUpdateTools = s.AutoUpdateTools;
        }
        finally
        {
            _isLoadingSettings = false;
        }
    }

    private void PersistSettings(Action<AppSettings> mutate)
    {
        if (_isLoadingSettings) return;
        _ = _settingsService.UpdateAsync(mutate);
    }

    partial void OnSelectedFormatChanged(MediaFormatOption value)
    {
        IsQualityEnabled = !value.IsAudioOnly;
    }

    partial void OnUrlTextChanged(string value)
    {
        UrlValidationMessage = null;
        _debounceCts?.Cancel();

        var trimmed = value?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            ClearPreview();
            return;
        }

        if (!UrlHelper.IsValidHttpUrl(trimmed, out _))
            return;

        if (!ToolsReady)
            return;

        _debounceCts = new CancellationTokenSource();
        var token = _debounceCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(550, token);
                await RunOnUiAsync(() => FetchPreviewAsync(trimmed));
            }
            catch (OperationCanceledException) { }
        }, token);
    }

    partial void OnHistorySearchChanged(string value) => RefreshHistoryView();

    partial void OnFilenameTemplateChanged(string value)
    {
        if (_isLoadingSettings) return;
        SelectedFilenamePreset = FilenamePresets.FirstOrDefault(p => p.Template == value);
        PersistSettings(s => s.FilenameTemplate = value);
    }

    partial void OnSelectedFilenamePresetChanged(FilenamePreset? value)
    {
        if (_isLoadingSettings || value is null) return;
        FilenameTemplate = value.Template;
    }

    partial void OnCopyToClipboardOnCompleteChanged(bool value) => PersistSettings(s => s.CopyToClipboardOnComplete = value);
    partial void OnAutoDetectClipboardUrlChanged(bool value)
    {
        PersistSettings(s => s.AutoDetectClipboardUrl = value);
        if (!_isLoadingSettings)
            ConfigureClipboardWatcher(value);
    }

    partial void OnDefaultFormatChanged(MediaFormatOption value) => PersistSettings(s => s.DefaultFormat = value.Kind);
    partial void OnDefaultQualityChanged(QualityPreset value) => PersistSettings(s => s.DefaultQuality = value.Option);
    partial void OnDefaultEncoderChanged(VideoEncoderOption value) => PersistSettings(s => s.DefaultEncoder = value.Kind);
    partial void OnPreferGpuEncodingChanged(bool value) => PersistSettings(s => s.PreferGpuEncoding = value);
    partial void OnMaxConcurrentDownloadsChanged(int value) => PersistSettings(s => s.MaxConcurrentDownloads = value);

    partial void OnSelectedThemeChanged(AppThemePreference value)
    {
        PersistSettings(s => s.Theme = value);
        if (!_isLoadingSettings)
            App.ApplyTheme(value);
    }

    partial void OnSelectedYtDlpChannelChanged(YtDlpChannel value) => PersistSettings(s => s.YtDlpChannel = value);
    partial void OnSelectedCookiesModeChanged(CookiesMode value) => PersistSettings(s => s.CookiesMode = value);
    partial void OnCookiesFilePathChanged(string value) => PersistSettings(s => s.CookiesFilePath = string.IsNullOrWhiteSpace(value) ? null : value);
    partial void OnMinimizeToTrayChanged(bool value) => PersistSettings(s => s.MinimizeToTray = value);
    partial void OnShowNotificationsChanged(bool value) => PersistSettings(s => s.ShowNotifications = value);
    partial void OnAutoCheckUpdatesChanged(bool value) => PersistSettings(s => s.AutoCheckUpdates = value);
    partial void OnAutoUpdateToolsChanged(bool value) => PersistSettings(s => s.AutoUpdateTools = value);

    [RelayCommand]
    private void Navigate(string tab) => ActiveTab = tab;

    [RelayCommand]
    private Task RetrySetupAsync() => EnsureToolsAsync();

    [RelayCommand]
    private void PasteUrl()
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                var text = Clipboard.GetText().Trim();
                if (!string.IsNullOrEmpty(text))
                {
                    UrlText = text;
                    _lastClipboardUrl = text;
                }
            }
        }
        catch { }
    }

    [RelayCommand]
    private void OpenDownloadFolder() => ShellService.OpenFolder(DownloadFolder);

    [RelayCommand]
    private void BrowseDownloadFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select download folder",
            InitialDirectory = Directory.Exists(DownloadFolder) ? DownloadFolder : null
        };

        if (dialog.ShowDialog() == true)
        {
            DownloadFolder = dialog.FolderName;
            PersistSettings(s => s.DownloadFolder = dialog.FolderName);
        }
    }

    [RelayCommand]
    private void BrowseCookiesFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Netscape cookies.txt file",
            Filter = "Cookies file (*.txt)|*.txt|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
            CookiesFilePath = dialog.FileName;
    }

    [RelayCommand]
    private void OpenLogsFolder() => ShellService.OpenFolder(_paths.LogsDir);

    [RelayCommand]
    private void SelectAllPlaylist(bool select)
    {
        foreach (var item in PlaylistEntries)
            item.IsSelected = select;
    }

    [RelayCommand]
    private async Task StartDownloadAsync()
    {
        if (!ToolsReady)
        {
            UrlValidationMessage = "Tools are still setting up. Please wait a moment.";
            return;
        }

        var url = UrlText?.Trim() ?? string.Empty;
        if (!UrlHelper.IsValidHttpUrl(url, out _))
        {
            UrlValidationMessage = "Paste a valid http:// or https:// link.";
            return;
        }

        UrlValidationMessage = null;

        // If the user hit Download immediately before preview finished, enqueue right away
        // (and let yt-dlp resolve title & metadata cleanly without blocking).
        var isPlaylistMatch = CurrentMedia is { IsPlaylist: true } cm &&
                              string.Equals(cm.Url, url, StringComparison.OrdinalIgnoreCase);

        int[]? playlistIndices = null;
        if (isPlaylistMatch && PlaylistEntries.Count > 0)
        {
            playlistIndices = PlaylistEntries.Where(e => e.IsSelected).Select(e => e.Index).ToArray();
            if (playlistIndices.Length == 0)
            {
                UrlValidationMessage = "Select at least one video from the playlist.";
                return;
            }
        }

        var request = new DownloadRequest
        {
            Url = url,
            OutputDirectory = DownloadFolder,
            Format = SelectedFormat.Kind,
            Quality = SelectedQuality.Option,
            Encoder = SelectedFormat.IsAudioOnly ? VideoEncoderKind.Original : SelectedEncoder.Kind,
            PreferGpuEncoding = PreferGpuEncoding,
            FilenameTemplate = FilenameTemplate,
            TitleHint = CurrentMedia is not null && string.Equals(CurrentMedia.Url, url, StringComparison.OrdinalIgnoreCase)
                ? CurrentMedia.Title
                : UrlHelper.GetDisplaySiteName(url) + " media",
            ThumbnailUrl = CurrentMedia is not null && string.Equals(CurrentMedia.Url, url, StringComparison.OrdinalIgnoreCase)
                ? CurrentMedia.ThumbnailUrl
                : null,
            SiteName = CurrentMedia is not null && string.Equals(CurrentMedia.Url, url, StringComparison.OrdinalIgnoreCase)
                ? CurrentMedia.SiteName
                : UrlHelper.GetDisplaySiteName(url),
            PlaylistIndices = playlistIndices,
            Extras = new DownloadExtras
            {
                EmbedThumbnail = EmbedThumbnail,
                EmbedMetadata = EmbedMetadata,
                DownloadSubtitles = DownloadSubtitles,
                EmbedSubtitles = EmbedSubtitles,
                RemoveSponsorSegments = RemoveSponsorSegments,
                ClipStart = ClipStart,
                ClipEnd = ClipEnd
            }
        };

        var snap = _queueService.Enqueue(request);
        LatestJob = QueueItems.FirstOrDefault(j => j.Id == snap.Id);
        ShowTransientToast(playlistIndices is { Length: > 0 }
            ? $"Queued {playlistIndices.Length} playlist items."
            : "Download started.");

        await Task.CompletedTask;
    }

    [RelayCommand]
    private void CancelJob(string? id)
    {
        if (!string.IsNullOrEmpty(id))
            _queueService.Cancel(id);
    }

    [RelayCommand]
    private void RetryJob(string? id)
    {
        if (!string.IsNullOrEmpty(id))
            _queueService.Retry(id);
    }

    [RelayCommand]
    private void ClearFinishedJobs()
    {
        _queueService.ClearFinished();
        for (var i = QueueItems.Count - 1; i >= 0; i--)
        {
            if (!QueueItems[i].IsActive)
                QueueItems.RemoveAt(i);
        }
    }

    [RelayCommand]
    private void OpenFile(string? path) => ShellService.OpenFile(path);

    [RelayCommand]
    private void RevealInFolder(string? path) => ShellService.RevealInFolder(path);

    [RelayCommand]
    private void CopyFile(string? path)
    {
        if (ShellService.CopyFileToClipboard(path))
            ShowTransientToast("File copied to clipboard.");
    }

    [RelayCommand]
    private void RedownloadHistory(HistoryEntryItem? item)
    {
        if (item is null) return;
        ActiveTab = "Download";
        SelectedFormat = MediaFormatOption.FromKind(item.Entry.Format);
        SelectedQuality = QualityOptions.FirstOrDefault(q => q.Option == item.Entry.Quality) ?? QualityOptions[3];
        UrlText = item.Url;
    }

    [RelayCommand]
    private async Task RemoveHistoryItemAsync(HistoryEntryItem? item)
    {
        if (item is null) return;
        await _historyService.RemoveAsync(item.Id);
        _allHistory.RemoveAll(e => e.Id == item.Id);
        RefreshHistoryView();
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        await _historyService.ClearAsync();
        _allHistory.Clear();
        RefreshHistoryView();
    }

    [RelayCommand]
    private async Task CheckAppUpdateAsync()
    {
        IsCheckingAppUpdate = true;
        try
        {
            var result = await _updateService.CheckAndDownloadAsync(force: true);
            AppUpdateStatusText = result;
        }
        finally
        {
            IsCheckingAppUpdate = false;
        }
    }

    [RelayCommand]
    private void OpenReleasesPage() => ShellService.OpenUrl(UpdateService.ReleasesPageUrl);

    [RelayCommand]
    private void RestartToUpdate()
    {
        if (IsUpdateReady)
            _updateService.ApplyAndRestart();
        else if (!string.IsNullOrWhiteSpace(PortableReleaseUrl))
            ShellService.OpenUrl(PortableReleaseUrl);
    }

    [RelayCommand]
    private async Task UpdateToolAsync(ToolKind kind)
    {
        var item = ToolStatuses.FirstOrDefault(t => t.Kind == kind);
        if (item is not null)
        {
            item.IsBusy = true;
            item.StatusText = "Updating...";
        }

        var progress = new Progress<ToolSetupProgress>(p => RunOnUi(() =>
        {
            if (item is not null && p.Kind == kind)
                item.StatusText = p.Status;
        }));

        await _toolManager.UpdateToolAsync(kind, progress);
        await RefreshToolStatusesAsync();
        ToolsReady = _toolManager.AreRequiredToolsInstalled;
    }

    [RelayCommand]
    private async Task RollbackYtDlpAsync()
    {
        if (_toolManager.RollbackYtDlp())
        {
            ShowTransientToast("Rolled back yt-dlp to previous version.");
            await RefreshToolStatusesAsync();
        }
    }

    [RelayCommand]
    private async Task ResetToolCacheAsync()
    {
        var confirm = MessageBox.Show(
            "Delete downloaded tools (yt-dlp, FFmpeg, Deno) and re-download them?",
            "Reset tool cache",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
            return;

        await _toolManager.ResetToolCacheAsync();
        ToolsReady = false;
        await RefreshToolStatusesAsync();
        await EnsureToolsAsync();
    }

    [RelayCommand]
    private async Task RefreshPreviewCommandAsync()
    {
        var url = UrlText?.Trim() ?? string.Empty;
        if (UrlHelper.IsValidHttpUrl(url, out _) && ToolsReady)
            await FetchPreviewAsync(url);
    }

    private async Task FetchPreviewAsync(string url)
    {
        _previewCts?.Cancel();
        _previewCts = new CancellationTokenSource();
        var ct = _previewCts.Token;

        IsFetchingPreview = true;
        UrlValidationMessage = null;
        try
        {
            var isPlaylist = UrlHelper.LooksLikePlaylist(url);
            var info = await _metadataService.FetchInfoAsync(url, fetchPlaylist: isPlaylist, ct);
            if (ct.IsCancellationRequested) return;

            CurrentMedia = info;
            PreviewTitle = info.Title;
            PreviewSiteBadge = info.SiteName;
            PreviewDurationBadge = info.IsPlaylist ? $"{info.Entries.Count} videos" : info.DurationFormatted;
            PreviewResolutionBadge = info.MaxResolution is { } mr ? $"{mr}p max" : null;
            PreviewSubtitle = info.Uploader;
            PreviewThumbnailUrl = info.ThumbnailUrl;
            IsPlaylistPreview = info.IsPlaylist && info.Entries.Count > 0;
            _queueService.UpdateActiveJobTitle(url, info.Title);

            PlaylistEntries.Clear();
            if (IsPlaylistPreview)
            {
                foreach (var entry in info.Entries)
                    PlaylistEntries.Add(new PlaylistEntryItem(entry));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                UrlValidationMessage = ex.Message;
                ClearPreview();
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                IsFetchingPreview = false;
        }
    }

    private void ClearPreview()
    {
        CurrentMedia = null;
        PreviewTitle = null;
        PreviewSubtitle = null;
        PreviewSiteBadge = null;
        PreviewDurationBadge = null;
        PreviewResolutionBadge = null;
        PreviewThumbnailUrl = null;
        IsPlaylistPreview = false;
        PlaylistEntries.Clear();
    }

    private async Task RefreshToolStatusesAsync()
    {
        var statuses = await _toolManager.GetStatusesAsync();
        RunOnUi(() =>
        {
            foreach (var status in statuses)
            {
                var existing = ToolStatuses.FirstOrDefault(t => t.Kind == status.Kind);
                if (existing is null)
                {
                    ToolStatuses.Add(new ToolStatusItem(status));
                }
                else
                {
                    existing.IsBusy = false;
                    existing.Apply(status);
                }
            }
        });
    }

    private void OnJobUpdated(DownloadJobSnapshot snap) => RunOnUi(() =>
    {
        var existing = QueueItems.FirstOrDefault(j => j.Id == snap.Id);
        if (existing is null)
        {
            existing = new DownloadJobItem(snap);
            QueueItems.Insert(0, existing);
        }
        else
        {
            existing.Apply(snap);
        }

        if (LatestJob?.Id == snap.Id || LatestJob is null)
            LatestJob = existing;

        ActiveDownloadCount = QueueItems.Count(j => j.IsActive);
        UpdateTaskbarProgress();
    });

    private void UpdateTaskbarProgress()
    {
        var active = QueueItems.Where(j => j.IsActive).ToList();
        if (active.Count == 0)
        {
            TaskbarProgressState = TaskbarItemProgressState.None;
            TaskbarProgressValue = 0;
        }
        else if (active.All(j => j.IsIndeterminate))
        {
            TaskbarProgressState = TaskbarItemProgressState.Indeterminate;
            TaskbarProgressValue = 0;
        }
        else
        {
            TaskbarProgressState = TaskbarItemProgressState.Normal;
            TaskbarProgressValue = Math.Clamp(active.Average(j => j.Percent) / 100.0, 0.0, 1.0);
        }
    }

    private void OnJobFinished(DownloadJobSnapshot snap) => RunOnUi(() =>
    {
        OnJobUpdated(snap);
        _allHistory = _historyService.GetSnapshot().ToList();
        RefreshHistoryView();

        if (snap.State == DownloadState.Completed)
        {
            if (CopyToClipboardOnComplete && ShellService.CopyFileToClipboard(snap.OutputFilePath))
                ShowTransientToast("Downloaded & copied to clipboard.");
            else
                ShowTransientToast("Download complete.");

            if (ShowNotifications && Application.Current.MainWindow?.IsActive != true)
                _trayService.ShowNotification("Download complete", snap.Title);
        }
        else if (snap.State == DownloadState.Failed && ShowNotifications && Application.Current.MainWindow?.IsActive != true)
        {
            _trayService.ShowNotification("Download failed", snap.Title, isError: true);
        }
    });

    private void OnUpdateStatusChanged(string text, int? percent) => RunOnUi(() =>
    {
        AppUpdateStatusText = text;
        if (percent is not null || IsUpdateReady)
        {
            ShowUpdateBanner = true;
            UpdateBannerText = text;
        }
    });

    private void OnUpdateReady(string version) => RunOnUi(() =>
    {
        IsUpdateReady = true;
        HasUpdateAction = true;
        UpdateActionLabel = "Restart to Update";
        ShowUpdateBanner = true;
        UpdateBannerText = $"Refine v{version} is ready to install.";
    });

    private void OnPortableUpdateAvailable(string version, string releaseUrl) => RunOnUi(() =>
    {
        IsUpdateReady = false;
        PortableReleaseUrl = releaseUrl;
        HasUpdateAction = true;
        UpdateActionLabel = "View Release";
        ShowUpdateBanner = true;
        UpdateBannerText = $"Refine v{version} is available on GitHub.";
    });

    private void RefreshHistoryView()
    {
        var query = HistorySearch?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(query)
            ? _allHistory
            : _allHistory.Where(e =>
                e.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (e.SiteName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                e.FormatLabel.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                e.Url.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        HistoryItems.Clear();
        foreach (var entry in filtered)
            HistoryItems.Add(new HistoryEntryItem(entry));
    }

    private void ConfigureClipboardWatcher(bool enabled)
    {
        if (!enabled)
        {
            _clipboardTimer?.Stop();
            _clipboardTimer = null;
            return;
        }

        if (_clipboardTimer is not null) return;
        _clipboardTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.2)
        };
        _clipboardTimer.Tick += (_, _) =>
        {
            try
            {
                if (!Clipboard.ContainsText()) return;
                var text = Clipboard.GetText().Trim();
                if (text == _lastClipboardUrl || !UrlHelper.IsValidHttpUrl(text, out _)) return;
                _lastClipboardUrl = text;
                if (string.IsNullOrWhiteSpace(UrlText))
                    UrlText = text;
            }
            catch { }
        };
        _clipboardTimer.Start();
    }

    private void ShowTransientToast(string message)
    {
        ToastMessage = message;
        IsToastVisible = true;
        _toastTimer?.Stop();
        _toastTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3.0) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            if (ToastMessage == message)
                IsToastVisible = false;
        };
        _toastTimer.Start();
    }

    private static void RunOnUi(Action action)
    {
        var disp = Application.Current?.Dispatcher;
        if (disp is null || disp.HasShutdownStarted) return;
        if (disp.CheckAccess()) action();
        else disp.BeginInvoke(action);
    }

    private static Task RunOnUiAsync(Func<Task> action)
    {
        var disp = Application.Current?.Dispatcher;
        if (disp is null || disp.HasShutdownStarted) return Task.CompletedTask;
        return disp.InvokeAsync(action).Task.Unwrap();
    }
}
