using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Mixcut.App.ViewModels;

namespace Mixcut.App.Views;

public partial class PreviewTimelinePane : UserControl
{
    private MainViewModel? _viewModel;
    private PropertyChangedEventHandler? _viewModelPropertyChangedHandler;

    public PreviewTimelinePane()
    {
        InitializeComponent();
    }

    public void AttachPreviewPlayer(MainViewModel viewModel)
    {
        DetachPreviewPlayer();

        _viewModel = viewModel;
        _viewModel.VideoView = PlayerView;
        PlayerView.Background = Brushes.Black;
        PlayerView.MediaPlayer = _viewModel.MediaPlayer;

        _viewModelPropertyChangedHandler = (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.HasPreviewMedia) ||
                args.PropertyName == nameof(MainViewModel.ShowVideoSurface))
            {
                SyncPreviewSurfaceVisibility();
            }
        };

        _viewModel.PropertyChanged += _viewModelPropertyChangedHandler;
        SyncPreviewSurfaceVisibility();
    }

    public void DetachPreviewPlayer()
    {
        if (_viewModel != null && _viewModelPropertyChangedHandler != null)
            _viewModel.PropertyChanged -= _viewModelPropertyChangedHandler;

        _viewModelPropertyChangedHandler = null;
        _viewModel = null;
    }

    public void FocusSubtitleSection()
    {
        FocusWorkbenchSection(SubtitleTimelineSection);
    }

    private void PreviewSurface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel?.PlayPauseCommand.CanExecute(null) == true)
            _viewModel.PlayPauseCommand.Execute(null);
    }

    private void SeekBackward_Click(object sender, RoutedEventArgs e)
    {
        SeekPreviewBy(-5);
    }

    private void SeekForward_Click(object sender, RoutedEventArgs e)
    {
        SeekPreviewBy(5);
    }

    private void PreviewProgressSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel == null || _viewModel.DurationSeconds <= 0)
            return;

        var pos = e.GetPosition(PreviewProgressSlider);
        var ratio = Math.Clamp(pos.X / Math.Max(1, PreviewProgressSlider.ActualWidth), 0, 1);
        var targetSeconds = PreviewProgressSlider.Minimum +
            ratio * (PreviewProgressSlider.Maximum - PreviewProgressSlider.Minimum);

        PreviewProgressSlider.Value = targetSeconds;
        _viewModel.PositionSeconds = targetSeconds;
        _viewModel.Seek(targetSeconds);
    }

    private void PreviewProgressThumb_DragStarted(object sender, DragStartedEventArgs e)
    {
        _viewModel?.BeginUserSeek();
    }

    private void PreviewProgressThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_viewModel == null)
            return;

        _viewModel.Seek(PreviewProgressSlider.Value);
        _viewModel.EndUserSeek();
    }

    private void SeekPreviewBy(double seconds)
    {
        if (_viewModel == null || _viewModel.DurationSeconds <= 0)
            return;

        var target = Math.Clamp(_viewModel.PositionSeconds + seconds, 0, _viewModel.DurationSeconds);
        _viewModel.Seek(target);
    }

    private void SyncPreviewSurfaceVisibility()
    {
        if (_viewModel == null)
            return;

        var showVideo = _viewModel.HasPreviewMedia && _viewModel.ShowVideoSurface;
        PlayerView.Visibility = showVideo ? Visibility.Visible : Visibility.Hidden;
        PreviewArtwork.Visibility = showVideo ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void FocusWorkbenchSection(FrameworkElement target)
    {
        target.BringIntoView();
        target.Focus();
    }
}
