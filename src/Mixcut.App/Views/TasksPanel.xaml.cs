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
                    TaskEmptyCard.Visibility = vm.HasTasks ? Visibility.Collapsed : Visibility.Visible;
                    TaskGrid.Visibility = vm.HasTasks ? Visibility.Visible : Visibility.Collapsed;
                }
            };
        }
    }
}
