using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RefineUI.ViewModels;

namespace RefineUI.Views;

public partial class DownloadView : UserControl
{
    public DownloadView()
    {
        InitializeComponent();
    }

    public void FocusUrlBox()
    {
        UrlTextBox.Focus();
        UrlTextBox.CaretIndex = UrlTextBox.Text?.Length ?? 0;
    }

    private void OnUrlKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainViewModel vm)
        {
            if (vm.StartDownloadCommand.CanExecute(null))
                vm.StartDownloadCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.Text) || e.Data.GetDataPresent(DataFormats.UnicodeText))
            e.Effects = DragDropEffects.Link;
        else
            e.Effects = DragDropEffects.None;

        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        var raw = e.Data.GetData(DataFormats.UnicodeText) as string
               ?? e.Data.GetData(DataFormats.Text) as string;
        if (!string.IsNullOrWhiteSpace(raw))
            vm.UrlText = raw.Trim();
    }
}
