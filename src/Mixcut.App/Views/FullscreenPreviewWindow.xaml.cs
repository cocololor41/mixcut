using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Mixcut.App.ViewModels;

namespace Mixcut.App.Views;

public partial class FullscreenPreviewWindow : Window
{
    private readonly MainViewModel _viewModel;

    public FullscreenPreviewWindow(MainViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
        DataContext = viewModel;
        FullscreenPlayerView.Background = Brushes.Black;
        FullscreenPlayerView.MediaPlayer = viewModel.MediaPlayer;
        _viewModel.VideoView = FullscreenPlayerView;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || e.Key == Key.F11)
        {
            Close();
            e.Handled = true;
        }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        FullscreenPlayerView.MediaPlayer = null;
        if (ReferenceEquals(_viewModel.VideoView, FullscreenPlayerView))
            _viewModel.VideoView = null;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ProgressSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not System.Windows.Controls.Slider slider || _viewModel.DurationSeconds <= 0)
            return;

        var pos = e.GetPosition(slider);
        var ratio = Math.Clamp(pos.X / Math.Max(1, slider.ActualWidth), 0, 1);
        var targetSeconds = slider.Minimum + ratio * (slider.Maximum - slider.Minimum);

        slider.Value = targetSeconds;
        _viewModel.PositionSeconds = targetSeconds;
        _viewModel.Seek(targetSeconds);
    }

    private void ProgressThumb_DragStarted(object sender, DragStartedEventArgs e)
    {
        _viewModel.BeginUserSeek();
    }

    private void ProgressThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Slider slider)
            return;

        _viewModel.Seek(slider.Value);
        _viewModel.EndUserSeek();
    }
}
