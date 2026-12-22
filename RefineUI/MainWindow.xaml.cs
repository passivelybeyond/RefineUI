using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using RefineUI.Helpers;
using RefineUI.ViewModels;
using RefineUI.Views;
using Wpf.Ui.Controls;

namespace RefineUI;

public partial class MainWindow : FluentWindow
{
    private readonly Dictionary<string, UserControl> _views = new(StringComparer.OrdinalIgnoreCase);
    private MainViewModel? _vm;
    private string? _currentTab;

    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        ShowTab("Download");
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnViewModelPropertyChanged;

        _vm = e.NewValue as MainViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            ShowTab(_vm.ActiveTab);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ActiveTab) && _vm is not null)
            ShowTab(_vm.ActiveTab);
    }

    private void ShowTab(string tabName)
    {
        if (string.IsNullOrWhiteSpace(tabName))
            return;

        if (!_views.TryGetValue(tabName, out var view))
        {
            view = tabName switch
            {
                "Queue" => new QueueView(),
                "History" => new HistoryView(),
                "Settings" => new SettingsView(),
                _ => new DownloadView()
            };

            Motion.SetRevealOnVisible(view, true);
            Motion.SetSlideDistance(view, 8);
            view.Visibility = Visibility.Collapsed;
            _views[tabName] = view;
            ViewHost.Children.Add(view);
        }

        if (string.Equals(_currentTab, tabName, StringComparison.OrdinalIgnoreCase) &&
            view.Visibility == Visibility.Visible)
        {
            return;
        }

        foreach (var kv in _views)
        {
            kv.Value.Visibility = string.Equals(kv.Key, tabName, StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        _currentTab = tabName;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && _vm is not null)
        {
            switch (e.Key)
            {
                case Key.D1:
                    _vm.ActiveTab = "Download";
                    e.Handled = true;
                    return;
                case Key.D2:
                    _vm.ActiveTab = "Queue";
                    e.Handled = true;
                    return;
                case Key.D3:
                    _vm.ActiveTab = "History";
                    e.Handled = true;
                    return;
                case Key.D4:
                    _vm.ActiveTab = "Settings";
                    e.Handled = true;
                    return;
                case Key.V when Keyboard.FocusedElement is not TextBoxBase:
                    _vm.ActiveTab = "Download";
                    _vm.PasteUrlCommand.Execute(null);
                    if (_views.TryGetValue("Download", out var v) && v is DownloadView dv)
                        dv.FocusUrlBox();
                    e.Handled = true;
                    return;
            }
        }

        base.OnPreviewKeyDown(e);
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

    protected override void OnClosed(EventArgs e)
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnViewModelPropertyChanged;

        base.OnClosed(e);
    }
}
