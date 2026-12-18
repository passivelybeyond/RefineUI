using System.Drawing;
using System.Windows;
using System.Windows.Forms;

namespace RefineUI.Services;

public sealed class TrayService : IDisposable
{
    private NotifyIcon? _notifyIcon;
    private Window? _window;

    public void Initialize(Window window, Action quitAction)
    {
        _window = window;

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Refine.ico");
        Icon? icon = null;
        if (File.Exists(iconPath))
        {
            try { icon = new Icon(iconPath); } catch { }
        }

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Refine", null, (_, _) => RestoreWindow());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => quitAction());

        _notifyIcon = new NotifyIcon
        {
            Text = "Refine",
            Icon = icon ?? SystemIcons.Application,
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => RestoreWindow();
        _notifyIcon.BalloonTipClicked += (_, _) => RestoreWindow();
    }

    public void ShowNotification(string title, string message, bool isError = false)
    {
        if (_notifyIcon is null) return;
        _notifyIcon.ShowBalloonTip(
            timeout: 4000,
            tipTitle: title,
            tipText: message,
            tipIcon: isError ? ToolTipIcon.Warning : ToolTipIcon.Info);
    }

    public void RestoreWindow()
    {
        if (_window is null) return;
        _window.Dispatcher.Invoke(() =>
        {
            _window.Show();
            if (_window.WindowState == WindowState.Minimized)
                _window.WindowState = WindowState.Normal;
            _window.Activate();
            _window.Focus();
        });
    }

    public void Dispose()
    {
        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
    }
}
