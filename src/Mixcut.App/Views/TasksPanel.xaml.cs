using System.Windows;
using System.Windows.Controls;
using Mixcut.App.ViewModels;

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
}
