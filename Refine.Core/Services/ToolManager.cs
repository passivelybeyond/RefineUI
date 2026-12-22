using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Refine.Core.Models;

namespace Refine.Core.Services;

public sealed class ToolManager
{
    private readonly RefinePaths _paths;
    private readonly SettingsService _settings;
    private readonly ILogger<ToolManager>? _logger;
    private readonly Lazy<HttpClient> _http;
    private readonly SemaphoreSlim _opLock = new(1, 1);

    public ToolManager(
        RefinePaths paths,
        SettingsService settings,
        ILogger<ToolManager>? logger = null,
        HttpClient? httpClient = null)
    {
        _paths = paths;
        _settings = settings;
        _logger = logger;
        _http = httpClient is not null
            ? new Lazy<HttpClient>(() => httpClient)
            : new Lazy<HttpClient>(CreateDefaultHttpClient);
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Refine/2.0");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public bool AreRequiredToolsInstalled =>
        File.Exists(_paths.YtDlpPath) &&
        File.Exists(_paths.FfmpegPath) &&
        File.Exists(_paths.FfprobePath);

    public async Task<IReadOnlyList<ToolStatus>> GetStatusesAsync(CancellationToken ct = default)
    {
        var ytExists = File.Exists(_paths.YtDlpPath);
        var ffExists = File.Exists(_paths.FfmpegPath);
        var fpExists = File.Exists(_paths.FfprobePath);
        var denoExists = File.Exists(_paths.DenoPath);

        var ytTask = ytExists
            ? RunVersionCommandAsync(_paths.YtDlpPath, "--version", ct)
            : Task.FromResult<string?>(null);
        var ffTask = ffExists
            ? RunVersionCommandAsync(_paths.FfmpegPath, "-version", ct)
            : Task.FromResult<string?>(null);
        var denoTask = denoExists
            ? RunVersionCommandAsync(_paths.DenoPath, "--version", ct)
            : Task.FromResult<string?>(null);

        await Task.WhenAll(ytTask, ffTask, denoTask).ConfigureAwait(false);

        var ytVersion = ytTask.Result?.Trim();
        var ffVersion = FormatFfmpegVersion(ffTask.Result);
        var denoVersion = FormatDenoVersion(denoTask.Result);

        return
        [
            new ToolStatus(
                ToolKind.YtDlp,
                "yt-dlp",
                ytExists,
                ytVersion,
                _paths.YtDlpPath,
                Required: true,
                ytExists ? "Installed" : "Not installed",
                CanRollback: File.Exists(_paths.YtDlpBackupPath)),
            new ToolStatus(
                ToolKind.Ffmpeg,
                "FFmpeg",
                ffExists && fpExists,
                ffVersion,
                _paths.FfmpegPath,
                Required: true,
                ffExists && fpExists ? "Installed" : "Not installed"),
            new ToolStatus(
                ToolKind.Deno,
                "Deno (YouTube JS)",
                denoExists,
                denoVersion,
                _paths.DenoPath,
                Required: false,
                denoExists ? "Installed" : "Recommended for full YouTube quality"),
        ];
    }

    public async Task<bool> EnsureAllToolsAsync(
        IProgress<ToolSetupProgress>? progress = null,
        CancellationToken ct = default)
    {
        await _opLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _paths.EnsureDirectories();

            var ytOk = File.Exists(_paths.YtDlpPath)
                || await InstallOrUpdateYtDlpInternalAsync(progress, ct).ConfigureAwait(false);

            var ffOk = (File.Exists(_paths.FfmpegPath) && File.Exists(_paths.FfprobePath))
                || await InstallOrUpdateFfmpegInternalAsync(progress, ct).ConfigureAwait(false);

            if (!File.Exists(_paths.DenoPath))
            {
                // Deno is strongly recommended for YouTube signature/n-sig solving,
                // but shouldn't hard-block other sites if a network hiccup happens.
                await InstallOrUpdateDenoInternalAsync(progress, ct).ConfigureAwait(false);
            }

            if (ytOk && ffOk && _settings.Current.AutoUpdateTools)
            {
                var lastCheck = _settings.Current.LastToolUpdateCheckUtc;
                if (lastCheck is null || DateTimeOffset.UtcNow - lastCheck.Value > TimeSpan.FromHours(24))
                {
                    await _settings.UpdateAsync(s => s.LastToolUpdateCheckUtc = DateTimeOffset.UtcNow, ct)
                        .ConfigureAwait(false);
                }
            }

            return ytOk && ffOk;
        }
        finally
        {
            _opLock.Release();
        }
    }

    public async Task<bool> UpdateToolAsync(
        ToolKind kind,
        IProgress<ToolSetupProgress>? progress = null,
        CancellationToken ct = default)
    {
        await _opLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _paths.EnsureDirectories();
            return kind switch
            {
                ToolKind.YtDlp => await InstallOrUpdateYtDlpInternalAsync(progress, ct).ConfigureAwait(false),
                ToolKind.Ffmpeg => await InstallOrUpdateFfmpegInternalAsync(progress, ct).ConfigureAwait(false),
                ToolKind.Deno => await InstallOrUpdateDenoInternalAsync(progress, ct).ConfigureAwait(false),
                _ => false
            };
        }
        finally
        {
            _opLock.Release();
        }
    }

    public async Task<bool> CheckAndUpdateYtDlpIfDueAsync(
        IProgress<ToolSetupProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!_settings.Current.AutoUpdateTools || !File.Exists(_paths.YtDlpPath))
            return false;

        var lastCheck = _settings.Current.LastToolUpdateCheckUtc;
        if (lastCheck is not null && DateTimeOffset.UtcNow - lastCheck.Value < TimeSpan.FromHours(24))
            return false;

        await _opLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var repo = GetYtDlpRepo();
            var release = await FetchLatestReleaseAsync(repo, ct).ConfigureAwait(false);
            await _settings.UpdateAsync(s => s.LastToolUpdateCheckUtc = DateTimeOffset.UtcNow, ct)
                .ConfigureAwait(false);

            if (release is null)
                return false;

            var localVersion = await RunVersionCommandAsync(_paths.YtDlpPath, "--version", ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(localVersion) &&
                string.Equals(localVersion.Trim(), release.TagName.Trim().TrimStart('v'), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return await InstallOrUpdateYtDlpInternalAsync(progress, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Background yt-dlp update check failed.");
            return false;
        }
        finally
        {
            _opLock.Release();
        }
    }

    public bool RollbackYtDlp()
    {
        if (!File.Exists(_paths.YtDlpBackupPath))
            return false;

        var tmp = _paths.YtDlpPath + ".rollback.tmp";
        File.Copy(_paths.YtDlpBackupPath, tmp, overwrite: true);
        File.Move(tmp, _paths.YtDlpPath, overwrite: true);
        return true;
    }

    public async Task ResetToolCacheAsync(CancellationToken ct = default)
    {
        await _opLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Directory.Exists(_paths.ToolsDir))
                Directory.Delete(_paths.ToolsDir, recursive: true);
            Directory.CreateDirectory(_paths.ToolsDir);
        }
        finally
        {
            _opLock.Release();
        }
    }

    private string GetYtDlpRepo() =>
        _settings.Current.YtDlpChannel == YtDlpChannel.Nightly
            ? "yt-dlp/yt-dlp-nightly-builds"
            : "yt-dlp/yt-dlp";

    private async Task<bool> InstallOrUpdateYtDlpInternalAsync(
        IProgress<ToolSetupProgress>? progress,
        CancellationToken ct)
    {
        var tmpExe = _paths.YtDlpPath + ".download.tmp";
        try
        {
            progress?.Report(new(ToolKind.YtDlp, "yt-dlp", "Fetching latest release..."));
            var repo = GetYtDlpRepo();
            var release = await FetchLatestReleaseAsync(repo, ct).ConfigureAwait(false);
            if (release is null)
            {
                progress?.Report(new(ToolKind.YtDlp, "yt-dlp", "Failed to fetch release metadata", IsError: true));
                return false;
            }

            var exeAsset = release.FindExact("yt-dlp.exe");
            var sumsAsset = release.FindExact("SHA2-256SUMS");
            if (exeAsset is null)
            {
                progress?.Report(new(ToolKind.YtDlp, "yt-dlp", "yt-dlp.exe asset not found in release", IsError: true));
                return false;
            }

            string? expectedSha = null;
            if (sumsAsset is not null)
            {
                var sumsText = await _http.Value.GetStringAsync(sumsAsset.DownloadUrl, ct).ConfigureAwait(false);
                expectedSha = ParseSha256Sums(sumsText, "yt-dlp.exe");
            }

            if (string.IsNullOrEmpty(expectedSha))
            {
                progress?.Report(new(ToolKind.YtDlp, "yt-dlp", "Missing SHA-256 checksum in release", IsError: true));
                return false;
            }

            await DownloadFileAsync(exeAsset.DownloadUrl, tmpExe, ToolKind.YtDlp, "yt-dlp", progress, ct)
                .ConfigureAwait(false);

            progress?.Report(new(ToolKind.YtDlp, "yt-dlp", "Verifying checksum..."));
            var actualSha = await ComputeSha256Async(tmpExe, ct).ConfigureAwait(false);
            if (!actualSha.Equals(expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(tmpExe);
                _logger?.LogError("yt-dlp SHA-256 mismatch. Expected {Expected}, got {Actual}.", expectedSha, actualSha);
                progress?.Report(new(ToolKind.YtDlp, "yt-dlp", "Checksum verification failed", IsError: true));
                return false;
            }

            var version = await RunVersionCommandAsync(tmpExe, "--version", ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(version))
            {
                TryDelete(tmpExe);
                progress?.Report(new(ToolKind.YtDlp, "yt-dlp", "Downloaded binary failed verification", IsError: true));
                return false;
            }

            if (File.Exists(_paths.YtDlpPath))
                File.Copy(_paths.YtDlpPath, _paths.YtDlpBackupPath, overwrite: true);

            File.Move(tmpExe, _paths.YtDlpPath, overwrite: true);
            progress?.Report(new(ToolKind.YtDlp, "yt-dlp", $"Installed ({version.Trim()})", 100));
            return true;
        }
        catch (Exception ex)
        {
            TryDelete(tmpExe);
            _logger?.LogError(ex, "Failed to install/update yt-dlp.");
            progress?.Report(new(ToolKind.YtDlp, "yt-dlp", $"Failed: {ex.Message}", IsError: true));
            return false;
        }
    }

    private async Task<bool> InstallOrUpdateFfmpegInternalAsync(
        IProgress<ToolSetupProgress>? progress,
        CancellationToken ct)
    {
        var tmpZip = Path.Combine(_paths.ToolsDir, "ffmpeg.download.tmp.zip");
        var extractDir = Path.Combine(_paths.ToolsDir, $"ffmpeg_extract_{Guid.NewGuid():N}");
        try
        {
            progress?.Report(new(ToolKind.Ffmpeg, "FFmpeg", "Fetching latest release..."));
            var release = await FetchLatestReleaseAsync("GyanD/codexffmpeg", ct).ConfigureAwait(false);
            var asset = release?.FindContains("essentials_build.zip");
            if (asset is null)
            {
                progress?.Report(new(ToolKind.Ffmpeg, "FFmpeg", "Release archive not found", IsError: true));
                return false;
            }

            await DownloadFileAsync(asset.DownloadUrl, tmpZip, ToolKind.Ffmpeg, "FFmpeg", progress, ct)
                .ConfigureAwait(false);

            progress?.Report(new(ToolKind.Ffmpeg, "FFmpeg", "Extracting..."));
            ExtractZipSafely(tmpZip, extractDir);

            var foundFfmpeg = Directory.EnumerateFiles(extractDir, "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault();
            var foundFfprobe = Directory.EnumerateFiles(extractDir, "ffprobe.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (foundFfmpeg is null || foundFfprobe is null)
            {
                progress?.Report(new(ToolKind.Ffmpeg, "FFmpeg", "ffmpeg.exe or ffprobe.exe missing from archive", IsError: true));
                return false;
            }

            var testVersion = await RunVersionCommandAsync(foundFfmpeg, "-version", ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(testVersion))
            {
                progress?.Report(new(ToolKind.Ffmpeg, "FFmpeg", "FFmpeg verification failed", IsError: true));
                return false;
            }

            var tmpFfmpeg = _paths.FfmpegPath + ".new.tmp";
            var tmpFfprobe = _paths.FfprobePath + ".new.tmp";
            File.Copy(foundFfmpeg, tmpFfmpeg, overwrite: true);
            File.Copy(foundFfprobe, tmpFfprobe, overwrite: true);
            File.Move(tmpFfmpeg, _paths.FfmpegPath, overwrite: true);
            File.Move(tmpFfprobe, _paths.FfprobePath, overwrite: true);

            progress?.Report(new(ToolKind.Ffmpeg, "FFmpeg", "Installed", 100));
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to install/update FFmpeg.");
            progress?.Report(new(ToolKind.Ffmpeg, "FFmpeg", $"Failed: {ex.Message}", IsError: true));
            return false;
        }
        finally
        {
            TryDelete(tmpZip);
            TryDeleteDir(extractDir);
        }
    }

    private async Task<bool> InstallOrUpdateDenoInternalAsync(
        IProgress<ToolSetupProgress>? progress,
        CancellationToken ct)
    {
        var tmpZip = Path.Combine(_paths.ToolsDir, "deno.download.tmp.zip");
        var extractDir = Path.Combine(_paths.ToolsDir, $"deno_extract_{Guid.NewGuid():N}");
        try
        {
            progress?.Report(new(ToolKind.Deno, "Deno", "Fetching latest release..."));
            var release = await FetchLatestReleaseAsync("denoland/deno", ct).ConfigureAwait(false);
            var asset = release?.FindExact("deno-x86_64-pc-windows-msvc.zip");
            if (asset is null)
            {
                progress?.Report(new(ToolKind.Deno, "Deno", "Windows build not found", IsError: true));
                return false;
            }

            var shaAsset = release?.FindExact("deno-x86_64-pc-windows-msvc.zip.sha256sum")
                        ?? release?.FindExact("deno-x86_64-pc-windows-msvc.zip.sha256");

            await DownloadFileAsync(asset.DownloadUrl, tmpZip, ToolKind.Deno, "Deno", progress, ct)
                .ConfigureAwait(false);

            if (shaAsset is not null)
            {
                progress?.Report(new(ToolKind.Deno, "Deno", "Verifying checksum..."));
                var shaText = await _http.Value.GetStringAsync(shaAsset.DownloadUrl, ct).ConfigureAwait(false);
                var expected = ParseSha256Sums(shaText, "deno-x86_64-pc-windows-msvc.zip") ?? ExtractFirstHexHash(shaText);
                if (!string.IsNullOrEmpty(expected))
                {
                    var actual = await ComputeSha256Async(tmpZip, ct).ConfigureAwait(false);
                    if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                    {
                        progress?.Report(new(ToolKind.Deno, "Deno", "Checksum verification failed", IsError: true));
                        return false;
                    }
                }
            }

            progress?.Report(new(ToolKind.Deno, "Deno", "Extracting..."));
            ExtractZipSafely(tmpZip, extractDir);

            var foundDeno = Directory.EnumerateFiles(extractDir, "deno.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (foundDeno is null)
            {
                progress?.Report(new(ToolKind.Deno, "Deno", "deno.exe missing from archive", IsError: true));
                return false;
            }

            var ver = await RunVersionCommandAsync(foundDeno, "--version", ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(ver))
            {
                progress?.Report(new(ToolKind.Deno, "Deno", "Deno verification failed", IsError: true));
                return false;
            }

            var tmpDeno = _paths.DenoPath + ".new.tmp";
            File.Copy(foundDeno, tmpDeno, overwrite: true);
            File.Move(tmpDeno, _paths.DenoPath, overwrite: true);

            progress?.Report(new(ToolKind.Deno, "Deno", "Installed", 100));
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to install/update Deno (optional YouTube JS runtime).");
            progress?.Report(new(ToolKind.Deno, "Deno", $"Skipped: {ex.Message}", IsError: true));
            return false;
        }
        finally
        {
            TryDelete(tmpZip);
            TryDeleteDir(extractDir);
        }
    }

    private async Task<GitHubRelease?> FetchLatestReleaseAsync(string repo, CancellationToken ct)
    {
        using var response = await _http.Value.GetAsync($"https://api.github.com/repos/{repo}/releases/latest", ct)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.Forbidden || response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new InvalidOperationException("GitHub API rate limit reached. Try again later.");

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
        var assets = new List<GitHubAsset>();
        if (root.TryGetProperty("assets", out var assetsEl))
        {
            foreach (var a in assetsEl.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                var url = a.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() ?? "" : "";
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(url))
                    assets.Add(new GitHubAsset(name, url));
            }
        }

        return new GitHubRelease(tag, assets);
    }

    private async Task DownloadFileAsync(
        string url,
        string destinationPath,
        ToolKind kind,
        string displayName,
        IProgress<ToolSetupProgress>? progress,
        CancellationToken ct)
    {
        using var response = await _http.Value.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? 0L;
        await using var src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

        var buffer = new byte[81920];
        long received = 0;
        var lastPct = -1;
        int read;
        while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            received += read;
            if (total > 0)
            {
                var pct = (int)(received * 100 / total);
                if (pct != lastPct)
                {
                    lastPct = pct;
                    progress?.Report(new(kind, displayName, $"Downloading... {pct}%", pct));
                }
            }
        }

        if (received == 0)
            throw new InvalidOperationException($"{displayName} download was empty.");
    }

    public static string? ParseSha256Sums(string content, string targetFileName)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;

        foreach (var rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                continue;

            var hash = parts[0];
            var fileName = parts[^1].TrimStart('*');
            if (hash.Length == 64 &&
                fileName.Equals(targetFileName, StringComparison.OrdinalIgnoreCase) &&
                hash.All(Uri.IsHexDigit))
            {
                return hash.ToLowerInvariant();
            }
        }

        return null;
    }

    public static string? ExtractFirstHexHash(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;

        var token = content.Trim().Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return token is { Length: 64 } && token.All(Uri.IsHexDigit) ? token.ToLowerInvariant() : null;
    }

    public static void ExtractZipSafely(string zipPath, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        var fullRoot = Path.GetFullPath(destinationDir);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
            fullRoot += Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            var destPath = Path.GetFullPath(Path.Combine(fullRoot, entry.FullName));
            if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Archive contains unsafe path: {entry.FullName}");

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destPath);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            entry.ExtractToFile(destPath, overwrite: true);
        }
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    private static async Task<string?> RunVersionCommandAsync(string exePath, string arg, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(exePath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process is null) return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            var output = await process.StandardOutput.ReadToEndAsync(timeoutCts.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            return process.ExitCode == 0 ? output.Trim() : null;
        }
        catch
        {
            return null;
        }
    }

    public static string? FormatFfmpegVersion(string? raw)
    {
        var line = ParseFirstLine(raw);
        if (string.IsNullOrWhiteSpace(line))
            return null;

        const string prefix = "ffmpeg version ";
        var value = line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? line[prefix.Length..].Trim()
            : line;

        var spaceIdx = value.IndexOf(' ');
        if (spaceIdx > 0)
            value = value[..spaceIdx];

        var buildIdx = value.IndexOf("_build", StringComparison.OrdinalIgnoreCase);
        if (buildIdx > 0)
            value = value[..buildIdx];

        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public static string? FormatDenoVersion(string? raw)
    {
        var line = ParseFirstLine(raw);
        if (string.IsNullOrWhiteSpace(line))
            return null;

        const string prefix = "deno ";
        var value = line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? line[prefix.Length..].Trim()
            : line;

        var spaceIdx = value.IndexOf(' ');
        if (spaceIdx > 0)
            value = value[..spaceIdx];

        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? ParseFirstLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDir(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }

    private sealed record GitHubAsset(string Name, string DownloadUrl);
    private sealed record GitHubRelease(string TagName, IReadOnlyList<GitHubAsset> Assets)
    {
        public GitHubAsset? FindExact(string name) =>
            Assets.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        public GitHubAsset? FindContains(string substring) =>
            Assets.FirstOrDefault(a => a.Name.Contains(substring, StringComparison.OrdinalIgnoreCase));
    }
}
