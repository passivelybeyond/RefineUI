using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using RefineUI.ViewModels;
using Wpf.Ui.Controls;

namespace RefineUI;

public partial class MainWindow : FluentWindow
{
    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is HwndSource source)
            source.AddHook(WndProc);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Program.ActivateMessageId)
        {
            Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
            Focus();
            handled = true;
        }

        return 0;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose && DataContext is MainViewModel vm && vm.MinimizeToTraySetting)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }
}
