using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Refine.Core.Services;
using Velopack;
using Velopack.Sources;

namespace RefineUI.Services;

public sealed class UpdateService
{
    public const string GitHubRepoUrl = "https://github.com/passivelybeyond/RefineUI";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/passivelybeyond/RefineUI/releases/latest";
    public const string ReleasesPageUrl = "https://github.com/passivelybeyond/RefineUI/releases/latest";

    private static readonly Lazy<HttpClient> PortableHttp = new(CreatePortableHttpClient);

    private readonly SettingsService _settings;
    private readonly ILogger<UpdateService> _logger;
    private readonly Lazy<UpdateManager> _manager;
    private UpdateInfo? _pendingUpdate;

    public bool IsInstalledViaVelopack => _manager.Value.IsInstalled;
    public bool IsUpdateReady => _pendingUpdate is not null;
    public string? AvailableVersion { get; private set; }
    public string? PortableReleaseUrl { get; private set; }

    public event Action<string, int?>? StatusChanged;
    public event Action<string>? UpdateReady;
    public event Action<string, string>? PortableUpdateAvailable;

    public UpdateService(SettingsService settings, ILogger<UpdateService> logger)
    {
        _settings = settings;
        _logger = logger;
        _manager = new Lazy<UpdateManager>(() =>
            new UpdateManager(new GithubSource(GitHubRepoUrl, accessToken: null, prerelease: false)));
    }

    private static HttpClient CreatePortableHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Refine/2.1");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static string GetCurrentVersionString()
    {
        var asm = Assembly.GetExecutingAssembly();
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plusIdx = info.IndexOf('+');
            return plusIdx > 0 ? info[..plusIdx] : info;
        }
        return asm.GetName().Version?.ToString(3) ?? "2.1.0";
    }

    public async Task<string> CheckAndDownloadAsync(bool force = false, CancellationToken ct = default)
    {
        if (!force && !_settings.Current.AutoCheckUpdates)
            return "Auto-check disabled.";

        if (!force && _settings.Current.LastAppUpdateCheckUtc is { } last &&
            DateTimeOffset.UtcNow - last < TimeSpan.FromHours(4))
        {
            if (IsUpdateReady) return $"Update v{AvailableVersion} ready to install.";
            if (PortableReleaseUrl is not null) return $"v{AvailableVersion} available on GitHub.";
            return _manager.Value.IsInstalled ? "Up to date." : "Up to date (portable).";
        }

        if (!_manager.Value.IsInstalled)
            return await CheckPortableReleaseAsync(ct).ConfigureAwait(false);

        try
        {
            StatusChanged?.Invoke("Checking for updates...", null);
            var update = await _manager.Value.CheckForUpdatesAsync().ConfigureAwait(false);
            await _settings.UpdateAsync(s => s.LastAppUpdateCheckUtc = DateTimeOffset.UtcNow, ct)
                .ConfigureAwait(false);

            if (update is null)
            {
                StatusChanged?.Invoke("Up to date.", null);
                return "Up to date.";
            }

            var targetVer = update.TargetFullRelease.Version.ToString();
            AvailableVersion = targetVer;
            StatusChanged?.Invoke($"Downloading v{targetVer}...", 0);

            await _manager.Value.DownloadUpdatesAsync(
                update,
                progress => StatusChanged?.Invoke($"Downloading v{targetVer}... {progress}%", progress))
                .ConfigureAwait(false);

            _pendingUpdate = update;
            StatusChanged?.Invoke($"Update v{targetVer} ready. Restart to apply.", 100);
            UpdateReady?.Invoke(targetVer);
            return $"Update v{targetVer} ready to install.";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "App update check failed.");
            var msg = $"Update check failed: {ex.Message}";
            StatusChanged?.Invoke(msg, null);
            return msg;
        }
    }

    private async Task<string> CheckPortableReleaseAsync(CancellationToken ct)
    {
        try
        {
            using var response = await PortableHttp.Value.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return "Couldn't check for updates.";

            await _settings.UpdateAsync(s => s.LastAppUpdateCheckUtc = DateTimeOffset.UtcNow, ct)
                .ConfigureAwait(false);

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
            var releaseUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;

            var remoteText = tag.Trim().TrimStart('v', 'V');
            var currentText = GetCurrentVersionString().Trim().TrimStart('v', 'V');
            if (Version.TryParse(remoteText, out var remote) &&
                Version.TryParse(currentText, out var current) &&
                remote > current)
            {
                AvailableVersion = remoteText;
                PortableReleaseUrl = releaseUrl;
                PortableUpdateAvailable?.Invoke(remoteText, releaseUrl);
                return $"v{remoteText} available on GitHub.";
            }

            return "Up to date (portable).";
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Portable release check failed.");
            return "Couldn't check for updates.";
        }
    }

    public void ApplyAndRestart()
    {
        if (_pendingUpdate is null || !_manager.Value.IsInstalled)
            return;

        _manager.Value.ApplyUpdatesAndRestart(_pendingUpdate);
    }
}
