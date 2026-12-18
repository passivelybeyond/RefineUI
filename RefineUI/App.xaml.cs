using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Refine.Core;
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
        ApplyTheme(settings.Theme);

        var mainVm = _services.GetRequiredService<MainViewModel>();
        var window = _services.GetRequiredService<MainWindow>();
        window.DataContext = mainVm;
        MainWindow = window;

        _trayService = _services.GetRequiredService<TrayService>();
        _trayService.Initialize(window, () =>
        {
            window.AllowClose = true;
            Shutdown();
        });

        window.Show();
        await mainVm.InitializeAsync();
    }

    public static void ApplyTheme(AppThemePreference preference)
    {
        var theme = preference switch
        {
            AppThemePreference.Light => ApplicationTheme.Light,
            AppThemePreference.Dark => ApplicationTheme.Dark,
            _ => ApplicationThemeManager.GetSystemTheme() == SystemTheme.Light
                ? ApplicationTheme.Light
                : ApplicationTheme.Dark
        };

        ApplicationThemeManager.Apply(theme);
    }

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
