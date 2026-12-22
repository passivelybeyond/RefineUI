using Refine.Core;
using Refine.Core.Models;
using Refine.Core.Services;
using Xunit;

namespace Refine.Tests;

public class UrlHelperTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", true)]
    [InlineData("https://www.tiktok.com/@user/video/123456789", true)]
    [InlineData("http://example.com/video", true)]
    [InlineData("", false)]
    [InlineData("not a url", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/Windows/System32/cmd.exe", false)]
    [InlineData("--exec calc.exe", false)]
    [InlineData("https://example.com/a\nb", false)]
    public void IsValidHttpUrl_ValidatesCorrectly(string input, bool expected)
    {
        Assert.Equal(expected, UrlHelper.IsValidHttpUrl(input, out _));
    }

    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=PL123", true)]
    [InlineData("https://www.youtube.com/watch?v=abc&list=PL123", true)]
    [InlineData("https://www.youtube.com/watch?v=abc", false)]
    [InlineData("https://www.tiktok.com/@u/video/123", false)]
    public void LooksLikePlaylist_DetectsPlaylists(string url, bool expected)
    {
        Assert.Equal(expected, UrlHelper.LooksLikePlaylist(url));
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc", null, "YouTube")]
    [InlineData("https://vm.tiktok.com/ZM123/", null, "TikTok")]
    [InlineData("https://x.com/user/status/123", null, "X (Twitter)")]
    [InlineData("https://v.redd.it/xyz", null, "Reddit")]
    [InlineData("https://clips.twitch.tv/FunClip", null, "Twitch")]
    [InlineData("https://example.org/vid", "youtube:tab", "YouTube")]
    public void GetDisplaySiteName_ReturnsFriendlyName(string url, string? extractor, string expected)
    {
        Assert.Equal(expected, UrlHelper.GetDisplaySiteName(url, extractor));
    }
}

public class YtdlpCommandBuilderTests
{
    [Fact]
    public void BuildDownloadArguments_UsesPortraitSafeH264SortAndNoQuiet()
    {
        var req = new DownloadRequest
        {
            Url = "https://www.tiktok.com/@user/video/123",
            OutputDirectory = @"C:\Users\Jöhn O'Brien\Videos\Refine",
            Format = MediaFormatKind.Mp4Compatible,
            Quality = VideoQualityOption.Fhd1080
        };

        var args = YtdlpCommandBuilder.BuildDownloadArguments(req, new AppSettings(), @"C:\tools", null);

        Assert.Contains("--no-quiet", args);
        Assert.Contains("--progress", args);
        Assert.Contains("--continue", args);
        Assert.DoesNotContain("--no-part", args);

        var sortIdx = args.ToList().IndexOf("-S");
        Assert.True(sortIdx >= 0);
        Assert.Equal("res:1080,vcodec:h264,acodec:m4a", args[sortIdx + 1]);

        // Option terminator must appear directly before URL
        Assert.Equal("--", args[^2]);
        Assert.Equal(req.Url, args[^1]);
    }

    [Fact]
    public void BuildDownloadArguments_RejectsNonHttpUrl()
    {
        var req = new DownloadRequest
        {
            Url = "--exec calc.exe",
            OutputDirectory = @"C:\temp"
        };

        Assert.Throws<ArgumentException>(() =>
            YtdlpCommandBuilder.BuildDownloadArguments(req, new AppSettings(), @"C:\tools", null));
    }

    [Fact]
    public void BuildDownloadArguments_AudioOnlyAndExtrasAndClipRange()
    {
        var req = new DownloadRequest
        {
            Url = "https://www.youtube.com/watch?v=abc",
            OutputDirectory = @"C:\out",
            Format = MediaFormatKind.Mp3,
            Extras = new DownloadExtras
            {
                EmbedThumbnail = true,
                EmbedMetadata = true,
                RemoveSponsorSegments = true,
                ClipStart = "00:30",
                ClipEnd = "01:45"
            }
        };

        var args = YtdlpCommandBuilder.BuildDownloadArguments(req, new AppSettings(), @"C:\tools", null);
        Assert.Contains("-x", args);
        Assert.Contains("--audio-format", args);
        Assert.Contains("mp3", args);
        Assert.Contains("--embed-thumbnail", args);
        Assert.Contains("--embed-metadata", args);
        Assert.Contains("--sponsorblock-remove", args);
        Assert.Contains("*00:30-01:45", args);
        Assert.Contains("--force-keyframes-at-cuts", args);
    }

    [Fact]
    public void SanitizeTemplate_BlocksTraversalAndRootedPaths()
    {
        Assert.Equal("%(title)s.%(ext)s", YtdlpCommandBuilder.SanitizeTemplate(@"..\..\evil.%(ext)s"));
        Assert.Equal("custom.%(ext)s", YtdlpCommandBuilder.SanitizeTemplate(@"C:\Windows\custom.%(ext)s"));
        Assert.Equal("%(uploader)s - %(title)s.%(ext)s",
            YtdlpCommandBuilder.SanitizeTemplate("%(uploader)s - %(title)s.%(ext)s"));
    }

    [Theory]
    [InlineData("00:45", "00:45")]
    [InlineData("1:02:03.5", "1:02:03.5")]
    [InlineData("90", "90")]
    [InlineData("invalid; rm -rf", null)]
    [InlineData("", null)]
    public void NormalizeTimestamp_ValidatesFormat(string raw, string? expected)
    {
        Assert.Equal(expected, YtdlpCommandBuilder.NormalizeTimestamp(raw));
    }
}

public class ProgressParserTests
{
    [Fact]
    public void TryParseProgress_StructuredLongEtaAndUnknownSpeed()
    {
        const string line = "REFINE_PROG| 42.5%| Unknown B/s|01:23:45|100.00MiB|42.50MiB";
        Assert.True(ProgressParser.TryParseProgress(line, out var p));
        Assert.Equal(42.5, p.Percent, 1);
        Assert.Null(p.Speed);
        Assert.Equal("01:23:45", p.Eta);
        Assert.Equal("100.00MiB", p.TotalSize);
    }

    [Fact]
    public void TryParseProgress_ClassicUnknownEtaDoesNotTruncate()
    {
        const string line = "[download]   0.0% of  142.00MiB at  Unknown B/s ETA Unknown";
        Assert.True(ProgressParser.TryParseProgress(line, out var p));
        Assert.Equal(0.0, p.Percent, 1);
        Assert.Null(p.Speed);
        Assert.Null(p.Eta);
    }

    [Fact]
    public void TryParseProgress_DetectsPostProcessing()
    {
        Assert.True(ProgressParser.TryParseProgress("[Merger] Merging formats into \"foo.mp4\"", out var p));
        Assert.True(p.IsIndeterminate);
        Assert.Contains("Merging", p.Phase);
    }

    [Theory]
    [InlineData(@"REFINE_FILE|C:\Users\Jöhn\Videos\clip.mp4", @"C:\Users\Jöhn\Videos\clip.mp4")]
    [InlineData(@"[download] C:\Users\Jöhn\Videos\clip.mp4 has already been downloaded", @"C:\Users\Jöhn\Videos\clip.mp4")]
    public void TryParseOutputFile_CapturesUnicodePath(string line, string expected)
    {
        Assert.True(ProgressParser.TryParseOutputFile(line, out var path));
        Assert.Equal(expected, path);
    }
}

public class PersistenceAndSecurityTests : IDisposable
{
    private readonly string _tempDir;
    private readonly RefinePaths _paths;

    public PersistenceAndSecurityTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RefineTests_{Guid.NewGuid():N}");
        _paths = new RefinePaths(
            appDataDir: Path.Combine(_tempDir, "appdata"),
            localDataDir: Path.Combine(_tempDir, "localdata"),
            defaultDownloadFolder: Path.Combine(_tempDir, "downloads"));
    }

    [Fact]
    public async Task SettingsService_MigratesV1AndIgnoresNullFolder()
    {
        Directory.CreateDirectory(_paths.AppDataDir);
        await File.WriteAllTextAsync(_paths.SettingsPath, """{"downloadFolder":null,"copyToClipboard":false}""");

        var svc = new SettingsService(_paths);
        var loaded = await svc.LoadAsync();

        Assert.Equal(AppSettings.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal(_paths.DefaultDownloadFolder, loaded.DownloadFolder);
        Assert.False(loaded.CopyToClipboardOnComplete);
    }

    [Fact]
    public async Task SettingsService_ClampsConcurrencyAndPersistsAtomically()
    {
        var svc = new SettingsService(_paths);
        await svc.UpdateAsync(s =>
        {
            s.MaxConcurrentDownloads = 99;
            s.DownloadFolder = Path.Combine(_tempDir, "custom");
        });

        var reloaded = await new SettingsService(_paths).LoadAsync();
        Assert.Equal(4, reloaded.MaxConcurrentDownloads);
        Assert.Equal(Path.Combine(_tempDir, "custom"), reloaded.DownloadFolder);
        Assert.False(File.Exists(_paths.SettingsPath + ".tmp"));
    }

    [Fact]
    public async Task HistoryService_AddsAndRemovesEntries()
    {
        var history = new HistoryService(_paths);
        await history.AddAsync(new HistoryEntry
        {
            Id = "job1",
            Url = "https://youtu.be/abc",
            Title = "Test Video",
            FormatLabel = "MP4 1080p",
            Format = MediaFormatKind.Mp4Compatible,
            Quality = VideoQualityOption.Fhd1080,
            State = DownloadState.Completed
        });

        var loaded = await new HistoryService(_paths).LoadAsync();
        Assert.Single(loaded);
        Assert.Equal("Test Video", loaded[0].Title);

        await history.RemoveAsync("job1");
        Assert.Empty(history.GetSnapshot());
    }

    [Fact]
    public void ToolManager_ParsesSha256SumsAndRejectsZipSlip()
    {
        const string sums = """
            0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  yt-dlp
            fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210  yt-dlp.exe
            """;

        Assert.Equal(
            "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210",
            ToolManager.ParseSha256Sums(sums, "yt-dlp.exe"));
        Assert.Null(ToolManager.ParseSha256Sums(sums, "missing.exe"));

        var evilZip = Path.Combine(_tempDir, "evil.zip");
        Directory.CreateDirectory(_tempDir);
        using (var archive = System.IO.Compression.ZipFile.Open(evilZip, System.IO.Compression.ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("../../outside.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("bad");
        }

        Assert.Throws<InvalidDataException>(() =>
            ToolManager.ExtractZipSafely(evilZip, Path.Combine(_tempDir, "extract")));
    }

    [Theory]
    [InlineData("ffmpeg version 9.1-essentials_build-www.gyan.dev Copyright (c) 2000-2026 the FFmpeg developers", "9.1-essentials")]
    [InlineData("ffmpeg version 7.1.1 Copyright (c) 2000-2025", "7.1.1")]
    [InlineData("", null)]
    public void ToolManager_FormatFfmpegVersion_ShortensOutput(string raw, string? expected)
    {
        Assert.Equal(expected, ToolManager.FormatFfmpegVersion(raw));
    }

    [Theory]
    [InlineData("deno 2.9.9 (stable, release, x86_64-pc-windows-msvc)", "2.9.9")]
    [InlineData("deno 2.3.1", "2.3.1")]
    [InlineData(null, null)]
    public void ToolManager_FormatDenoVersion_ShortensOutput(string? raw, string? expected)
    {
        Assert.Equal(expected, ToolManager.FormatDenoVersion(raw));
    }

    [Fact]
    public void MetadataService_UsesShortSideForPortraitResolutions()
    {
        const string sampleJson = """
            {
              "title": "Vertical TikTok",
              "extractor_key": "TikTok",
              "uploader": "@creator",
              "duration": 27.5,
              "formats": [
                { "width": 1080, "height": 1920, "vcodec": "h264" },
                { "width": 576, "height": 1024, "vcodec": "h264" },
                { "vcodec": "none", "acodec": "aac" }
              ]
            }
            """;

        var info = MetadataService.ParseMetadataJson("https://www.tiktok.com/@creator/video/1", sampleJson);
        Assert.Equal("TikTok", info.SiteName);
        Assert.Equal(1080, info.MaxResolution);
        Assert.Equal("0:27", info.DurationFormatted);
        Assert.False(info.IsPlaylist);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}

public class FfmpegEncoderServiceTests
{
    [Fact]
    public void BuildEncodeArguments_H264CpuUsesLibx264AndYuv420p()
    {
        var args = FfmpegEncoderService.BuildEncodeArguments("in.webm", "out.mp4", VideoEncoderKind.H264, "libx264");
        Assert.Contains("libx264", args);
        Assert.Contains("yuv420p", args);
        Assert.Contains("aac", args);
        Assert.Contains("+faststart", args);
        Assert.Equal("out.mp4", args[^1]);
    }

    [Fact]
    public void BuildEncodeArguments_H264NvencUsesHardwarePreset()
    {
        var args = FfmpegEncoderService.BuildEncodeArguments("in.mp4", "out.mp4", VideoEncoderKind.H264, "h264_nvenc");
        Assert.Contains("h264_nvenc", args);
        Assert.Contains("-cq", args);
        Assert.DoesNotContain("-crf", args);
    }

    [Fact]
    public void BuildEncodeArguments_Av1CpuUsesLibaomAv1()
    {
        var args = FfmpegEncoderService.BuildEncodeArguments("in.mp4", "out.mp4", VideoEncoderKind.Av1, "libaom-av1");
        Assert.Contains("libaom-av1", args);
        Assert.Contains("-row-mt", args);
    }

    [Fact]
    public void BuildEncodeArguments_DnxHrHqAndProResUsePcmAudio()
    {
        var dnx = FfmpegEncoderService.BuildEncodeArguments("in.mp4", "out.mov", VideoEncoderKind.DnxHrHq, "dnxhd");
        Assert.Contains("dnxhr_hq", dnx);
        Assert.Contains("pcm_s16le", dnx);

        var prores = FfmpegEncoderService.BuildEncodeArguments("in.mp4", "out.mov", VideoEncoderKind.ProRes422, "prores_ks");
        Assert.Contains("prores_ks", prores);
        Assert.Contains("pcm_s16le", prores);
    }

    [Fact]
    public void TryParseOutTimeMicroseconds_ParsesAndCalculatesPercent()
    {
        Assert.True(FfmpegEncoderService.TryParseOutTimeMicroseconds("out_time_us=5000000", out var us));
        Assert.Equal(5_000_000, us);
        Assert.Equal(50.0, FfmpegEncoderService.CalculatePercent(us, 10_000_000), 1);
        Assert.False(FfmpegEncoderService.TryParseOutTimeMicroseconds("out_time_us=N/A", out _));
        Assert.Equal(0.0, FfmpegEncoderService.CalculatePercent(100, 0));
    }

    [Fact]
    public void ResolveOutputPath_ChangesExtensionCleanly()
    {
        var resolved = FfmpegEncoderService.ResolveOutputPath(@"C:\Videos\clip.webm", "mov");
        Assert.Equal(@"C:\Videos\clip.mov", resolved);
    }
}
