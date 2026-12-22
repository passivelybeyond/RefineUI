using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Refine.Core.Models;
using Refine.Core.Services;
using RefineUI.Services;
using RefineUI.ViewModels;
using Wpf.Ui.Appearance;

namespace RefineUI;

public partial class App : Application
{
    private readonly ServiceProvider _services;
    private TrayService? _trayService;

    public App(ServiceProvider services)
    {
        _services = services;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var settingsService = _services.GetRequiredService<SettingsService>();
        var settings = await settingsService.LoadAsync();

        // App.xaml already loads ThemesDictionary Theme="Dark"; only reload resources if Light is active.
        var resolvedTheme = ResolveTheme(settings.Theme);
        if (resolvedTheme == ApplicationTheme.Light)
            ApplicationThemeManager.Apply(ApplicationTheme.Light);

        var mainVm = _services.GetRequiredService<MainViewModel>();
        mainVm.SetInitialToolsReady(_services.GetRequiredService<ToolManager>().AreRequiredToolsInstalled);

        var window = _services.GetRequiredService<MainWindow>();
        window.DataContext = mainVm;
        MainWindow = window;

        window.ContentRendered += OnFirstContentRendered;
        window.Show();
    }

    private void OnFirstContentRendered(object? sender, EventArgs e)
    {
        if (sender is not MainWindow window) return;
        window.ContentRendered -= OnFirstContentRendered;

        var logger = _services.GetService<ILogger<App>>();
        logger?.LogInformation("Window rendered in {ElapsedMs}ms", Program.StartupStopwatch.ElapsedMilliseconds);

        // Defer WinForms NotifyIcon creation and history/tool/update work until after frame 1 paints.
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, async () =>
        {
            _trayService = _services.GetRequiredService<TrayService>();
            _trayService.Initialize(window, () =>
            {
                window.AllowClose = true;
                Shutdown();
            });

            var mainVm = _services.GetRequiredService<MainViewModel>();
            await mainVm.InitializeAsync();
        });
    }

    private static ApplicationTheme ResolveTheme(AppThemePreference preference) => preference switch
    {
        AppThemePreference.Light => ApplicationTheme.Light,
        AppThemePreference.Dark => ApplicationTheme.Dark,
        _ => ApplicationThemeManager.GetSystemTheme() == SystemTheme.Light
            ? ApplicationTheme.Light
            : ApplicationTheme.Dark
    };

    public static void ApplyTheme(AppThemePreference preference) =>
        ApplicationThemeManager.Apply(ResolveTheme(preference));

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _trayService?.Dispose();
            _services.GetRequiredService<DownloadQueueService>().Dispose();
            _services.GetRequiredService<ProcessJobObject>().Dispose();
            _services.Dispose();
        }
        catch (Exception ex)
        {
            var logger = _services.GetService<ILogger<App>>();
            logger?.LogWarning(ex, "Error during shutdown cleanup.");
        }

        base.OnExit(e);
    }
}
