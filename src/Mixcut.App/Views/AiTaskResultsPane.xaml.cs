using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Mixcut.App.ViewModels;
using Mixcut.Core.Models;

namespace Mixcut.App.Views;

public partial class AiTaskResultsPane : UserControl
{
    public AiTaskResultsPane()
    {
        InitializeComponent();
    }

    public void FocusSettingsSection()
    {
        FocusWorkbenchSection(SmartMixSettingsSection);
    }

    public void FocusOutputResultsSection()
    {
        FocusWorkbenchSection(OutputResultsSection);
    }

    private void TaskCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        if (sender is FrameworkElement { DataContext: MixTask task })
        {
            viewModel.SelectedTask = task;
            if (e.ClickCount >= 2)
                viewModel.PlayCompletedTaskOutput(task);
        }
    }

    private static void FocusWorkbenchSection(FrameworkElement target)
    {
        target.BringIntoView();
        target.Focus();
    }
}
