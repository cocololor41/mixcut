using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Mixcut.App.ViewModels;

namespace Mixcut.App.Views;

public partial class PreviewPanel : UserControl
{
    public PreviewPanel()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is MainViewModel vm)
        {
            // Inject VideoView into the ViewModel
            vm.VideoView = PlayerView;
            PlayerView.Background = Brushes.Black;
            PlayerView.Visibility = Visibility.Hidden;
            PlayerView.MediaPlayer = vm.MediaPlayer;

            vm.PropertyChanged += (s, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.HasPreviewMedia) ||
                    args.PropertyName == nameof(MainViewModel.ShowVideoSurface))
                {
                    SyncPreviewSurfaceVisibility(vm);
                }
            };
        }
    }

    private void SyncPreviewSurfaceVisibility(MainViewModel vm)
    {
        var shouldShowVideoSurface = vm.HasPreviewMedia && vm.ShowVideoSurface;
        PlayerView.Visibility = shouldShowVideoSurface ? Visibility.Visible : Visibility.Hidden;
        PreviewEmptyGuide.Visibility = shouldShowVideoSurface ? Visibility.Collapsed : Visibility.Visible;
    }
}
