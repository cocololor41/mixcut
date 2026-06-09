using System.Diagnostics;
using System.IO;
using System.Windows;
using Mixcut.App.ViewModels;

namespace Mixcut.App.Views;

public partial class GenerationExplanationWindow : Window
{
    public GenerationExplanationWindow()
    {
        InitializeComponent();
    }

    private void OpenDebugPathButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not GenerationExplanationViewModel { HasDebugPath: true } viewModel)
            return;

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(viewModel.DebugPath)}\"")
        {
            UseShellExecute = true
        });
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
