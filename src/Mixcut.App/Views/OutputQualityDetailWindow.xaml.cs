using System.Diagnostics;
using System.IO;
using System.Windows;
using Mixcut.App.ViewModels;

namespace Mixcut.App.Views;

public partial class OutputQualityDetailWindow : Window
{
    public OutputQualityDetailWindow()
    {
        InitializeComponent();
    }

    private void OpenAuditButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not OutputQualityDetailViewModel { HasAuditPath: true } viewModel)
            return;

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(viewModel.AuditPath)}\"")
        {
            UseShellExecute = true
        });
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
