using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Refine.Core.Models;

namespace Refine.Core.Services;

public sealed class DownloadQueueService : IDisposable
{
    private readonly RefinePaths _paths;
    private readonly SettingsService _settings;
    private readonly HistoryService _history;
    private readonly ProcessJobObject _jobObject;
    private readonly FfmpegEncoderService? _encoder;
    private readonly ILogger<DownloadQueueService>? _logger;

    private readonly object _sync = new();
    private readonly List<JobRuntime> _jobs = [];
    private int _runningCount;
    private bool _disposed;

    public event Action<DownloadJobSnapshot>? JobUpdated;
    public event Action<DownloadJobSnapshot>? JobFinished;

    public DownloadQueueService(
        RefinePaths paths,
        SettingsService settings,
        HistoryService history,
        ProcessJobObject jobObject,
        FfmpegEncoderService? encoder = null,
        ILogger<DownloadQueueService>? logger = null)
    {
        _paths = paths;
        _settings = settings;
        _history = history;
        _jobObject = jobObject;
        _encoder = encoder;
        _logger = logger;
    }

    public void UpdateActiveJobTitle(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(title))
            return;

        List<DownloadJobSnapshot> updated = [];
        lock (_sync)
        {
            foreach (var j in _jobs)
            {
                if (j.Snapshot.State is DownloadState.Queued or DownloadState.Downloading or DownloadState.PostProcessing &&
                    string.Equals(j.Snapshot.Request.Url, url.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    j.Snapshot.Title.EndsWith(" media", StringComparison.Ordinal))
                {
                    j.Snapshot = j.Snapshot with { Title = title };
                    updated.Add(j.Snapshot);
                }
            }
        }

        foreach (var snap in updated)
            JobUpdated?.Invoke(snap);
    }

    public IReadOnlyList<DownloadJobSnapshot> GetJobsSnapshot()
    {
        lock (_sync)
            return _jobs.Select(j => j.Snapshot).ToList();
    }

    public DownloadJobSnapshot Enqueue(DownloadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var id = Guid.NewGuid().ToString("N")[..10];
        var snapshot = new DownloadJobSnapshot
        {
            Id = id,
            Request = request,
            Title = string.IsNullOrWhiteSpace(request.TitleHint) ? request.Url : request.TitleHint,
            State = DownloadState.Queued,
            StatusText = "Queued"
        };

        var runtime = new JobRuntime(snapshot);
        lock (_sync)
        {
            _jobs.Insert(0, runtime);
        }

        JobUpdated?.Invoke(runtime.Snapshot);
        TryStartNext();
        return runtime.Snapshot;
    }

    public void Cancel(string jobId)
    {
        JobRuntime? runtime;
        lock (_sync)
        {
            runtime = _jobs.FirstOrDefault(j => j.Snapshot.Id == jobId);
            if (runtime is null) return;

            if (runtime.Snapshot.State == DownloadState.Queued)
            {
                runtime.Snapshot = runtime.Snapshot with
                {
                    State = DownloadState.Cancelled,
                    StatusText = "Cancelled",
                    IsIndeterminate = false
                };
                runtime.Cts.Cancel();
                JobUpdated?.Invoke(runtime.Snapshot);
                JobFinished?.Invoke(runtime.Snapshot);
                return;
            }
        }

        runtime.Cts.Cancel();
        runtime.TryKillProcess();
    }

    public DownloadJobSnapshot? Retry(string jobId)
    {
        DownloadRequest? request = null;
        lock (_sync)
        {
            var old = _jobs.FirstOrDefault(j => j.Snapshot.Id == jobId);
            if (old is null || old.Snapshot.State is not (DownloadState.Failed or DownloadState.Cancelled))
                return null;
            request = old.Snapshot.Request;
        }

        return Enqueue(request);
    }

    public void ClearFinished()
    {
        lock (_sync)
        {
            _jobs.RemoveAll(j => j.Snapshot.State is DownloadState.Completed or DownloadState.Failed or DownloadState.Cancelled);
        }
    }

    private void TryStartNext()
    {
        if (_disposed) return;

        var maxConcurrent = Math.Clamp(_settings.Current.MaxConcurrentDownloads, 1, 4);
        List<JobRuntime> toStart = [];

        lock (_sync)
        {
            while (_runningCount < maxConcurrent)
            {
                // Start oldest queued job first (FIFO)
                var next = _jobs.LastOrDefault(j => j.Snapshot.State == DownloadState.Queued);
                if (next is null) break;

                next.Snapshot = next.Snapshot with
                {
                    State = DownloadState.Downloading,
                    IsIndeterminate = true,
                    StatusText = "Starting..."
                };
                _runningCount++;
                toStart.Add(next);
            }
        }

        foreach (var runtime in toStart)
        {
            JobUpdated?.Invoke(runtime.Snapshot);
            _ = Task.Run(() => RunJobAsync(runtime));
        }
    }

    private async Task RunJobAsync(JobRuntime runtime)
    {
        var req = runtime.Snapshot.Request;
        string? outputFilePath = null;
        var stderrLines = new List<string>();
        string? lastErrorLine = null;

        try
        {
            if (!File.Exists(_paths.YtDlpPath) || !File.Exists(_paths.FfmpegPath))
                throw new InvalidOperationException("Required tools (yt-dlp / FFmpeg) are not installed.");

            Directory.CreateDirectory(req.OutputDirectory);

            var args = YtdlpCommandBuilder.BuildDownloadArguments(
                req,
                _settings.Current,
                _paths.ToolsDir,
                File.Exists(_paths.DenoPath) ? _paths.DenoPath : null);

            var psi = new ProcessStartInfo(_paths.YtDlpPath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);

            _logger?.LogInformation("Starting download {JobId} for {Url}", runtime.Snapshot.Id, req.Url);

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start yt-dlp.");

            runtime.AttachProcess(process);
            _jobObject.TryAssignProcess(process);

            var stdoutTask = Task.Run(async () =>
            {
                while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
                {

                    if (ProgressParser.TryParseOutputFile(line, out var fp))
                    {
                        outputFilePath = fp;
                        continue;
                    }

                    if (line.Contains("ERROR:", StringComparison.OrdinalIgnoreCase))
                        lastErrorLine = line;

                    if (ProgressParser.TryParseProgress(line, out var prog))
                    {
                        var isPost = prog.Phase != "Downloading";
                        UpdateRuntime(runtime, s => s with
                        {
                            State = isPost ? DownloadState.PostProcessing : DownloadState.Downloading,
                            Percent = prog.Percent,
                            IsIndeterminate = prog.IsIndeterminate,
                            Speed = prog.Speed,
                            Eta = prog.Eta,
                            StatusText = BuildStatusText(prog)
                        });
                    }
                }
            });

            var stderrTask = Task.Run(async () =>
            {
                while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        lock (stderrLines)
                        {
                            if (stderrLines.Count > 40) stderrLines.RemoveAt(0);
                            stderrLines.Add(line);
                        }
                        if (line.Contains("ERROR:", StringComparison.OrdinalIgnoreCase))
                            lastErrorLine = line;
                    }
                }
            });

            await Task.WhenAll(stdoutTask, stderrTask, process.WaitForExitAsync(runtime.Cts.Token))
                .ConfigureAwait(false);

            if (runtime.Cts.IsCancellationRequested)
                throw new OperationCanceledException(runtime.Cts.Token);

            if (process.ExitCode != 0)
            {
                string combinedErr;
                lock (stderrLines)
                    combinedErr = lastErrorLine ?? string.Join("\n", stderrLines);
                var message = MetadataService.ExtractFriendlyError(combinedErr)
                    ?? $"yt-dlp exited with code {process.ExitCode}.";
                throw new InvalidOperationException(message);
            }

            // Replace generic "<Site> media" placeholder with actual filename stem once known.
            var resolvedTitle = runtime.Snapshot.Title;
            if (!string.IsNullOrWhiteSpace(outputFilePath) &&
                resolvedTitle.EndsWith(" media", StringComparison.Ordinal))
            {
                var stem = Path.GetFileNameWithoutExtension(outputFilePath);
                if (!string.IsNullOrWhiteSpace(stem))
                    resolvedTitle = stem;
            }

            // Optional second-stage FFmpeg re-encode (H.264, HEVC, AV1, DNxHR HQ, ProRes 422).
            var formatInfo = MediaFormatOption.FromKind(req.Format);
            if (!formatInfo.IsAudioOnly &&
                req.Encoder != VideoEncoderKind.Original &&
                _encoder is not null &&
                !string.IsNullOrWhiteSpace(outputFilePath) &&
                File.Exists(outputFilePath))
            {
                var encodeProgress = new Progress<DownloadProgressUpdate>(p =>
                    UpdateRuntime(runtime, s => s with
                    {
                        Title = resolvedTitle,
                        State = DownloadState.PostProcessing,
                        Percent = p.Percent,
                        IsIndeterminate = p.IsIndeterminate,
                        Speed = null,
                        Eta = null,
                        StatusText = p.IsIndeterminate ? $"{p.Phase}..." : $"{p.Phase} {p.Percent:0.0}%"
                    }));

                outputFilePath = await _encoder.EncodeAsync(
                    outputFilePath,
                    req.Encoder,
                    req.PreferGpuEncoding,
                    encodeProgress,
                    runtime.AttachProcess,
                    runtime.Cts.Token).ConfigureAwait(false);
            }

            UpdateRuntime(runtime, s => s with
            {
                Title = resolvedTitle,
                State = DownloadState.Completed,
                Percent = 100,
                IsIndeterminate = false,
                Speed = null,
                Eta = null,
                OutputFilePath = outputFilePath,
                StatusText = "Completed"
            });

            _logger?.LogInformation("Completed download {JobId}: {File}", runtime.Snapshot.Id, outputFilePath);
        }
        catch (OperationCanceledException)
        {
            runtime.TryKillProcess();
            UpdateRuntime(runtime, s => s with
            {
                State = DownloadState.Cancelled,
                IsIndeterminate = false,
                Speed = null,
                Eta = null,
                StatusText = "Cancelled"
            });
            _logger?.LogInformation("Cancelled download {JobId}", runtime.Snapshot.Id);
        }
        catch (Exception ex)
        {
            runtime.TryKillProcess();
            UpdateRuntime(runtime, s => s with
            {
                State = DownloadState.Failed,
                IsIndeterminate = false,
                Speed = null,
                Eta = null,
                ErrorMessage = ex.Message,
                StatusText = ex.Message
            });
            _logger?.LogWarning(ex, "Download {JobId} failed.", runtime.Snapshot.Id);
        }
        finally
        {
            runtime.DetachProcess();
            lock (_sync)
                _runningCount = Math.Max(0, _runningCount - 1);

            await RecordHistoryAsync(runtime.Snapshot).ConfigureAwait(false);
            JobFinished?.Invoke(runtime.Snapshot);
            TryStartNext();
        }
    }

    private async Task RecordHistoryAsync(DownloadJobSnapshot snap)
    {
        try
        {
            long? sizeBytes = null;
            if (!string.IsNullOrWhiteSpace(snap.OutputFilePath) && File.Exists(snap.OutputFilePath))
                sizeBytes = new FileInfo(snap.OutputFilePath).Length;

            var formatInfo = MediaFormatOption.FromKind(snap.Request.Format);
            var formatLabel = formatInfo.IsAudioOnly
                ? formatInfo.Extension.ToUpperInvariant()
                : $"{formatInfo.Extension.ToUpperInvariant()} {(snap.Request.Quality == VideoQualityOption.Best ? "Best" : $"{(int)snap.Request.Quality}p")}";
            if (!formatInfo.IsAudioOnly && snap.Request.Encoder != VideoEncoderKind.Original)
            {
                var encOpt = VideoEncoderOption.FromKind(snap.Request.Encoder);
                formatLabel = $"{encOpt.OutputExtension.ToUpperInvariant()} · {snap.Request.Encoder}";
            }
            await _history.AddAsync(new HistoryEntry
            {
                Id = snap.Id,
                Url = snap.Request.Url,
                Title = snap.Title,
                SiteName = snap.Request.SiteName ?? UrlHelper.GetDisplaySiteName(snap.Request.Url),
                ThumbnailUrl = snap.Request.ThumbnailUrl,
                OutputFilePath = snap.OutputFilePath,
                FormatLabel = formatLabel,
                Format = snap.Request.Format,
                Quality = snap.Request.Quality,
                State = snap.State,
                ErrorMessage = snap.ErrorMessage,
                CompletedAtUtc = DateTimeOffset.UtcNow,
                FileSizeBytes = sizeBytes
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to record history entry for {JobId}", snap.Id);
        }
    }

    private void UpdateRuntime(JobRuntime runtime, Func<DownloadJobSnapshot, DownloadJobSnapshot> mutate)
    {
        DownloadJobSnapshot updated;
        lock (_sync)
        {
            updated = mutate(runtime.Snapshot);
            runtime.Snapshot = updated;
        }
        JobUpdated?.Invoke(updated);
    }

    private static string BuildStatusText(DownloadProgressUpdate p)
    {
        if (p.Phase != "Downloading")
            return p.Phase;

        var parts = new List<string> { $"{p.Percent:0.0}%" };
        if (!string.IsNullOrEmpty(p.Speed)) parts.Add(p.Speed);
        if (!string.IsNullOrEmpty(p.Eta)) parts.Add($"ETA {p.Eta}");
        return string.Join(" · ", parts);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        List<JobRuntime> snapshot;
        lock (_sync)
            snapshot = _jobs.ToList();

        foreach (var j in snapshot)
        {
            j.Cts.Cancel();
            j.TryKillProcess();
            j.Cts.Dispose();
        }
    }

    private sealed class JobRuntime
    {
        private readonly object _procLock = new();
        private Process? _process;

        public DownloadJobSnapshot Snapshot { get; set; }
        public CancellationTokenSource Cts { get; } = new();

        public JobRuntime(DownloadJobSnapshot initial) => Snapshot = initial;

        public void AttachProcess(Process process)
        {
            lock (_procLock)
                _process = process;
        }

        public void DetachProcess()
        {
            lock (_procLock)
                _process = null;
        }

        public void TryKillProcess()
        {
            Process? proc;
            lock (_procLock)
                proc = _process;

            if (proc is null) return;
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch { }
        }
    }
}
