using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Mixcut.App.ViewModels;
using Mixcut.Core.Models;

namespace Mixcut.App.Views;

public partial class TasksPanel : UserControl
{
    public TasksPanel()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is MainViewModel vm)
        {
            vm.PropertyChanged += (s, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.HasTasks))
                {
                    // 任务队列 DataGrid 通过 Visibility 绑定自动切换，无需代码后门
                }
            };
        }
    }
    private void QueueGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid { SelectedItem: MixTask task } && DataContext is MainViewModel vm)
            vm.PlayCompletedTaskOutput(task);
    }
}
