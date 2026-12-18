namespace Refine.Core;

public sealed class RefinePaths
{
    public string AppDataDir { get; }
    public string LocalDataDir { get; }
    public string ToolsDir { get; }
    public string LogsDir { get; }
    public string SettingsPath { get; }
    public string HistoryPath { get; }
    public string DefaultDownloadFolder { get; }

    public string YtDlpPath => Path.Combine(ToolsDir, "yt-dlp.exe");
    public string YtDlpBackupPath => Path.Combine(ToolsDir, "yt-dlp.exe.bak");
    public string FfmpegPath => Path.Combine(ToolsDir, "ffmpeg.exe");
    public string FfprobePath => Path.Combine(ToolsDir, "ffprobe.exe");
    public string DenoPath => Path.Combine(ToolsDir, "deno.exe");

    public RefinePaths(string? appDataDir = null, string? localDataDir = null, string? defaultDownloadFolder = null)
    {
        AppDataDir = appDataDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Refine");
        LocalDataDir = localDataDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Refine");

        ToolsDir = Path.Combine(LocalDataDir, "tools");
        LogsDir = Path.Combine(LocalDataDir, "logs");
        SettingsPath = Path.Combine(AppDataDir, "settings.json");
        HistoryPath = Path.Combine(LocalDataDir, "history.json");

        if (!string.IsNullOrWhiteSpace(defaultDownloadFolder))
        {
            DefaultDownloadFolder = defaultDownloadFolder;
        }
        else
        {
            var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            DefaultDownloadFolder = !string.IsNullOrWhiteSpace(videos)
                ? Path.Combine(videos, "Refine")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Refine");
        }
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(AppDataDir);
        Directory.CreateDirectory(LocalDataDir);
        Directory.CreateDirectory(ToolsDir);
        Directory.CreateDirectory(LogsDir);
    }
}
