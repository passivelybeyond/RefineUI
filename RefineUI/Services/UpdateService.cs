using System.Reflection;
using Microsoft.Extensions.Logging;
using Refine.Core.Services;
using Velopack;
using Velopack.Sources;

namespace RefineUI.Services;

public sealed class UpdateService
{
    public const string GitHubRepoUrl = "https://github.com/passivelybeyond/RefineUI";

    private readonly SettingsService _settings;
    private readonly ILogger<UpdateService> _logger;
    private readonly UpdateManager _manager;
    private UpdateInfo? _pendingUpdate;

    public bool IsInstalledViaVelopack => _manager.IsInstalled;
    public bool IsUpdateReady => _pendingUpdate is not null;
    public string? AvailableVersion => _pendingUpdate?.TargetFullRelease.Version.ToString();

    public event Action<string, int?>? StatusChanged;
    public event Action<string>? UpdateReady;

    public UpdateService(SettingsService settings, ILogger<UpdateService> logger)
    {
        _settings = settings;
        _logger = logger;
        var source = new GithubSource(GitHubRepoUrl, accessToken: null, prerelease: false);
        _manager = new UpdateManager(source);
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
        return asm.GetName().Version?.ToString(3) ?? "2.0.0";
    }

    public async Task<string> CheckAndDownloadAsync(bool force = false, CancellationToken ct = default)
    {
        if (!_manager.IsInstalled)
        {
            return "Dev / portable build — updates apply to installed builds.";
        }

        if (!force && !_settings.Current.AutoCheckUpdates)
            return "Auto-check disabled.";

        if (!force && _settings.Current.LastAppUpdateCheckUtc is { } last &&
            DateTimeOffset.UtcNow - last < TimeSpan.FromHours(4))
        {
            return IsUpdateReady ? $"Update {AvailableVersion} ready to install." : "Up to date.";
        }

        try
        {
            StatusChanged?.Invoke("Checking for updates…", null);
            var update = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
            await _settings.UpdateAsync(s => s.LastAppUpdateCheckUtc = DateTimeOffset.UtcNow, ct)
                .ConfigureAwait(false);

            if (update is null)
            {
                StatusChanged?.Invoke("You're on the latest version.", null);
                return "Up to date.";
            }

            var targetVer = update.TargetFullRelease.Version.ToString();
            StatusChanged?.Invoke($"Downloading v{targetVer}…", 0);

            await _manager.DownloadUpdatesAsync(
                update,
                progress => StatusChanged?.Invoke($"Downloading v{targetVer}… {progress}%", progress))
                .ConfigureAwait(false);

            _pendingUpdate = update;
            StatusChanged?.Invoke($"Update v{targetVer} ready — restart to apply.", 100);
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

    public void ApplyAndRestart()
    {
        if (_pendingUpdate is null || !_manager.IsInstalled)
            return;

        _manager.ApplyUpdatesAndRestart(_pendingUpdate);
    }
}
