using System.Diagnostics;
using System.IO;
using System.Windows;
using Mixcut.App.ViewModels;

namespace Mixcut.App.Views;

public partial class OutputPlanEvaluationReportWindow : Window
{
    public OutputPlanEvaluationReportWindow()
    {
        InitializeComponent();
    }

    private void OpenReportButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not OutputPlanEvaluationReportViewModel { HasReportPath: true } viewModel)
            return;

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(viewModel.ReportPath)}\"")
        {
            UseShellExecute = true
        });
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
