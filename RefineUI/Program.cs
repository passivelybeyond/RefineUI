using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Refine.Core;
using Refine.Core.Services;
using RefineUI.Services;
using RefineUI.ViewModels;
using Serilog;
using Velopack;

namespace RefineUI;

public static class Program
{
    private const string SingleInstanceMutexName = @"Local\Refine_MediaDownloader_SingleInstance_v2";
    private const string ActivateMessageName = "Refine_ActivateWindow_v2";

    public static readonly uint ActivateMessageId = RegisterWindowMessageW(ActivateMessageName);
    public static Stopwatch StartupStopwatch { get; } = new();

    [STAThread]
    public static void Main(string[] args)
    {
        // 1. Velopack MUST run before WPF initializes to handle install/update/uninstall hooks.
        VelopackApp.Build().Run();

        // 2. Enforce single instance per user session; focus existing window if already open.
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            PostMessageW((nint)0xFFFF /* HWND_BROADCAST */, ActivateMessageId, 0, 0);
            return;
        }

        StartupStopwatch.Start();

        // 3. Configure rotating structured file logging in %LocalAppData%\Refine\logs\.
        var paths = new RefinePaths();
        paths.EnsureDirectories();

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                path: Path.Combine(paths.LogsDir, "refine-.log"),
                rollingInterval: RollingInterval.Day,
                fileSizeLimitBytes: 5 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: 3,
                shared: true)
            .CreateLogger();

        Log.Information("Refine starting (version {Version})", UpdateService.GetCurrentVersionString());

        // 4. Build DI container.
        var services = ConfigureServices(paths);

        // 5. Launch WPF application with global exception guards.
        var app = new App(services);
        app.InitializeComponent();

        app.DispatcherUnhandledException += (_, exArgs) =>
        {
            Log.Error(exArgs.Exception, "Unhandled UI exception.");
            MessageBox.Show(
                $"Something went wrong:\n\n{exArgs.Exception.Message}\n\nDetails were written to:\n{paths.LogsDir}",
                "Refine",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            exArgs.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
        {
            if (exArgs.ExceptionObject is Exception ex)
                Log.Fatal(ex, "Unhandled domain exception.");
        };

        TaskScheduler.UnobservedTaskException += (_, exArgs) =>
        {
            Log.Warning(exArgs.Exception, "Unobserved task exception.");
            exArgs.SetObserved();
        };

        try
        {
            app.Run();
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    private static ServiceProvider ConfigureServices(RefinePaths paths)
    {
        var sc = new ServiceCollection();

        sc.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog(dispose: false);
        });

        sc.AddSingleton(paths);
        sc.AddSingleton<ProcessJobObject>();
        sc.AddSingleton<SettingsService>();
        sc.AddSingleton<HistoryService>();
        sc.AddSingleton<ToolManager>();
        sc.AddSingleton<MetadataService>();
        sc.AddSingleton<FfmpegEncoderService>();
        sc.AddSingleton<DownloadQueueService>();
        sc.AddSingleton<UpdateService>();
        sc.AddSingleton<TrayService>();
        sc.AddSingleton<MainViewModel>();
        sc.AddSingleton<MainWindow>();

        return sc.BuildServiceProvider();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);
}
