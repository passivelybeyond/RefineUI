using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Refine.Core.Models;

namespace Refine.Core.Services;

public sealed class FfmpegEncoderService
{
    private readonly RefinePaths _paths;
    private readonly ProcessJobObject _jobObject;
    private readonly ILogger<FfmpegEncoderService>? _logger;
    private readonly ConcurrentDictionary<string, bool> _encoderProbeCache = new(StringComparer.OrdinalIgnoreCase);

    public FfmpegEncoderService(
        RefinePaths paths,
        ProcessJobObject jobObject,
        ILogger<FfmpegEncoderService>? logger = null)
    {
        _paths = paths;
        _jobObject = jobObject;
        _logger = logger;
    }

    public async Task<string> ResolveCodecNameAsync(
        VideoEncoderKind encoder,
        bool preferGpu,
        CancellationToken ct)
    {
        if (preferGpu)
        {
            var candidates = GetGpuCandidates(encoder);
            foreach (var candidate in candidates)
            {
                if (await ProbeEncoderWorksAsync(candidate, ct).ConfigureAwait(false))
                    return candidate;
            }
        }

        return GetSoftwareCodecName(encoder);
    }

    public async Task<string> EncodeAsync(
        string inputPath,
        VideoEncoderKind encoder,
        bool preferGpu,
        IProgress<DownloadProgressUpdate>? progress,
        Action<Process>? attachProcess,
        CancellationToken ct)
    {
        if (encoder == VideoEncoderKind.Original || !File.Exists(inputPath))
            return inputPath;

        if (!File.Exists(_paths.FfmpegPath))
            throw new InvalidOperationException("FFmpeg is not installed.");

        var option = VideoEncoderOption.FromKind(encoder);
        var targetPath = ResolveOutputPath(inputPath, option.OutputExtension);
        var tmpPath = BuildTempPath(targetPath, option.OutputExtension);
        var durationUs = await ProbeDurationMicrosecondsAsync(inputPath, ct).ConfigureAwait(false);
        var codecName = await ResolveCodecNameAsync(encoder, preferGpu, ct).ConfigureAwait(false);
        var args = BuildEncodeArguments(inputPath, tmpPath, encoder, codecName);

        var label = GetPhaseLabel(encoder, codecName);
        progress?.Report(new DownloadProgressUpdate
        {
            Percent = 0,
            Phase = label,
            IsIndeterminate = durationUs <= 0
        });

        _logger?.LogInformation("Encoding {Input} -> {Output} using {Codec}", inputPath, targetPath, codecName);

        try
        {
            var psi = new ProcessStartInfo(_paths.FfmpegPath)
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

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start FFmpeg.");

            attachProcess?.Invoke(process);
            _jobObject.TryAssignProcess(process);

            var stderrTail = new List<string>();
            var stdoutTask = Task.Run(async () =>
            {
                while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    if (TryParseOutTimeMicroseconds(line, out var outUs) && durationUs > 0)
                    {
                        var pct = CalculatePercent(outUs, durationUs);
                        progress?.Report(new DownloadProgressUpdate
                        {
                            Percent = pct,
                            Phase = label,
                            IsIndeterminate = false
                        });
                    }
                }
            });

            var stderrTask = Task.Run(async () =>
            {
                while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    lock (stderrTail)
                    {
                        if (stderrTail.Count > 20) stderrTail.RemoveAt(0);
                        stderrTail.Add(line);
                    }
                }
            });

            await Task.WhenAll(stdoutTask, stderrTask, process.WaitForExitAsync(ct)).ConfigureAwait(false);

            if (ct.IsCancellationRequested)
                throw new OperationCanceledException(ct);

            if (process.ExitCode != 0 || !File.Exists(tmpPath) || new FileInfo(tmpPath).Length == 0)
            {
                string detail;
                lock (stderrTail)
                    detail = stderrTail.LastOrDefault() ?? $"FFmpeg exited with code {process.ExitCode}.";
                throw new InvalidOperationException(detail);
            }

            File.Move(tmpPath, targetPath, overwrite: true);

            if (!string.Equals(inputPath, targetPath, StringComparison.OrdinalIgnoreCase) && File.Exists(inputPath))
            {
                try { File.Delete(inputPath); } catch { }
            }

            return targetPath;
        }
        catch
        {
            TryDelete(tmpPath);
            throw;
        }
    }

    public static IReadOnlyList<string> BuildEncodeArguments(
        string inputPath,
        string outputPath,
        VideoEncoderKind encoder,
        string codecName)
    {
        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-progress", "pipe:1",
            "-nostats",
            "-i", inputPath
        };

        switch (encoder)
        {
            case VideoEncoderKind.H264:
                args.AddRange(["-c:v", codecName]);
                if (codecName == "libx264")
                    args.AddRange(["-preset", "fast", "-crf", "20"]);
                else if (codecName.EndsWith("_nvenc", StringComparison.Ordinal))
                    args.AddRange(["-preset", "p4", "-cq", "22"]);
                else if (codecName.EndsWith("_qsv", StringComparison.Ordinal))
                    args.AddRange(["-global_quality", "22"]);
                else if (codecName.EndsWith("_amf", StringComparison.Ordinal))
                    args.AddRange(["-quality", "balanced", "-rc", "cqp", "-qp_i", "22", "-qp_p", "22"]);
                args.AddRange(["-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart"]);
                break;

            case VideoEncoderKind.Hevc:
                args.AddRange(["-c:v", codecName]);
                if (codecName == "libx265")
                    args.AddRange(["-preset", "fast", "-crf", "24", "-tag:v", "hvc1"]);
                else if (codecName.EndsWith("_nvenc", StringComparison.Ordinal))
                    args.AddRange(["-preset", "p4", "-cq", "25", "-tag:v", "hvc1"]);
                else if (codecName.EndsWith("_qsv", StringComparison.Ordinal))
                    args.AddRange(["-global_quality", "25", "-tag:v", "hvc1"]);
                else if (codecName.EndsWith("_amf", StringComparison.Ordinal))
                    args.AddRange(["-quality", "balanced", "-rc", "cqp", "-qp_i", "25", "-qp_p", "25", "-tag:v", "hvc1"]);
                args.AddRange(["-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart"]);
                break;

            case VideoEncoderKind.Av1:
                args.AddRange(["-c:v", codecName]);
                if (codecName == "libaom-av1")
                    args.AddRange(["-cpu-used", "6", "-crf", "32", "-row-mt", "1"]);
                else if (codecName.EndsWith("_nvenc", StringComparison.Ordinal))
                    args.AddRange(["-preset", "p4", "-cq", "30"]);
                else if (codecName.EndsWith("_qsv", StringComparison.Ordinal))
                    args.AddRange(["-global_quality", "30"]);
                else if (codecName.EndsWith("_amf", StringComparison.Ordinal))
                    args.AddRange(["-quality", "balanced", "-rc", "cqp", "-qp_i", "30", "-qp_p", "30"]);
                args.AddRange(["-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart"]);
                break;

            case VideoEncoderKind.DnxHrHq:
                args.AddRange(["-c:v", "dnxhd", "-profile:v", "dnxhr_hq", "-pix_fmt", "yuv422p", "-c:a", "pcm_s16le"]);
                break;

            case VideoEncoderKind.ProRes422:
                args.AddRange(["-c:v", "prores_ks", "-profile:v", "2", "-pix_fmt", "yuv422p10le", "-c:a", "pcm_s16le"]);
                break;
        }

        args.Add(outputPath);
        return args;
    }

    public static string GetSoftwareCodecName(VideoEncoderKind encoder) => encoder switch
    {
        VideoEncoderKind.H264 => "libx264",
        VideoEncoderKind.Hevc => "libx265",
        VideoEncoderKind.Av1 => "libaom-av1",
        VideoEncoderKind.DnxHrHq => "dnxhd",
        VideoEncoderKind.ProRes422 => "prores_ks",
        _ => "copy"
    };

    public static IReadOnlyList<string> GetGpuCandidates(VideoEncoderKind encoder) => encoder switch
    {
        VideoEncoderKind.H264 => ["h264_nvenc", "h264_qsv", "h264_amf"],
        VideoEncoderKind.Hevc => ["hevc_nvenc", "hevc_qsv", "hevc_amf"],
        VideoEncoderKind.Av1 => ["av1_nvenc", "av1_qsv", "av1_amf"],
        _ => []
    };

    public static string ResolveOutputPath(string inputPath, string targetExtension)
    {
        var dir = Path.GetDirectoryName(inputPath) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(inputPath);
        return Path.Combine(dir, $"{stem}.{targetExtension}");
    }

    public static string BuildTempPath(string targetPath, string targetExtension) =>
        $"{targetPath}.encoding.tmp.{targetExtension}";

    public static bool TryParseOutTimeMicroseconds(string line, out long microseconds)
    {
        microseconds = 0;
        if (string.IsNullOrWhiteSpace(line))
            return false;

        // FFmpeg emits out_time_us=<microseconds> (and sometimes out_time_ms= with microseconds too).
        const string usPrefix = "out_time_us=";
        if (line.StartsWith(usPrefix, StringComparison.Ordinal))
            return long.TryParse(line[usPrefix.Length..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out microseconds)
                && microseconds >= 0;

        return false;
    }

    public static double CalculatePercent(long currentUs, long totalUs)
    {
        if (totalUs <= 0) return 0;
        return Math.Clamp((double)currentUs / totalUs * 100.0, 0, 100);
    }

    private static string GetPhaseLabel(VideoEncoderKind encoder, string codecName)
    {
        var shortName = encoder switch
        {
            VideoEncoderKind.H264 => "H.264",
            VideoEncoderKind.Hevc => "HEVC",
            VideoEncoderKind.Av1 => "AV1",
            VideoEncoderKind.DnxHrHq => "DNxHR HQ",
            VideoEncoderKind.ProRes422 => "ProRes 422",
            _ => "video"
        };

        var hwTag = codecName.Contains("_nvenc", StringComparison.Ordinal) ? " NVENC"
            : codecName.Contains("_qsv", StringComparison.Ordinal) ? " QSV"
            : codecName.Contains("_amf", StringComparison.Ordinal) ? " AMF"
            : string.Empty;

        return $"Encoding {shortName}{hwTag}";
    }

    private async Task<bool> ProbeEncoderWorksAsync(string codecName, CancellationToken ct)
    {
        if (_encoderProbeCache.TryGetValue(codecName, out var cached))
            return cached;

        var works = false;
        try
        {
            var psi = new ProcessStartInfo(_paths.FfmpegPath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var a in new[]
            {
                "-hide_banner", "-loglevel", "error",
                "-f", "lavfi", "-i", "color=c=black:s=256x256:d=0.1",
                "-frames:v", "1", "-c:v", codecName,
                "-pix_fmt", "yuv420p", "-f", "null", "-"
            })
            {
                psi.ArgumentList.Add(a);
            }

            using var process = Process.Start(psi);
            if (process is not null)
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                works = process.ExitCode == 0;
            }
        }
        catch
        {
            works = false;
        }

        _encoderProbeCache[codecName] = works;
        return works;
    }

    private async Task<long> ProbeDurationMicrosecondsAsync(string inputPath, CancellationToken ct)
    {
        if (!File.Exists(_paths.FfprobePath))
            return 0;

        try
        {
            var psi = new ProcessStartInfo(_paths.FfprobePath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            foreach (var a in new[]
            {
                "-v", "error", "-show_entries", "format=duration",
                "-of", "default=noprint_wrappers=1:nokey=1", inputPath
            })
            {
                psi.ArgumentList.Add(a);
            }

            using var process = Process.Start(psi);
            if (process is null) return 0;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            var output = await process.StandardOutput.ReadToEndAsync(timeoutCts.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

            if (process.ExitCode == 0 &&
                double.TryParse(output.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) &&
                seconds > 0)
            {
                return (long)(seconds * 1_000_000);
            }
        }
        catch { }

        return 0;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
