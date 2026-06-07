using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Mixcut.App.ViewModels;

namespace Mixcut.App.Views;

public partial class PreviewPanel : UserControl
{
    private MainViewModel? _vm;
    private HwndSource? _hwndSource;
    private PropertyChangedEventHandler? _vmPropertyChangedHandler;
    private Visibility _lastPlayerVisibility = Visibility.Hidden;
    private Visibility _lastGuideVisibility = Visibility.Visible;
    private long _lastSizeLogMs;
    private const int WM_LBUTTONDOWN = 0x0201;

    public PreviewPanel()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // HwndHost 的原生窗口吞噬所有 WPF 鼠标事件，只能用 Win32 消息钩子拦截
        Mixcut.FFmpeg.VideoPipelineLog.Write(
            "PreviewPanel.Loaded",
            $"player={PlayerView.ActualWidth:F0}x{PlayerView.ActualHeight:F0} panel={ActualWidth:F0}x{ActualHeight:F0}");
        _hwndSource = null;
        UpdatePreviewTrackZoomLayout();
        UpdatePreviewTrackProgressIndicator();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_LBUTTONDOWN || _vm == null)
            return IntPtr.Zero;

        // lParam 是顶层 HWND 的客户端坐标；命中区域也必须转换到同一坐标系。
        var x = lParam.ToInt32() & 0xFFFF;
        var y = (lParam.ToInt32() >> 16) & 0xFFFF;
        var clickPt = new Point(x, y);

        var root = _hwndSource?.RootVisual as UIElement;
        if (root == null || PlayerView.ActualWidth <= 0 || PlayerView.ActualHeight <= 0)
            return IntPtr.Zero;

        var origin = PlayerView.TranslatePoint(new Point(0, 0), root);
        var rect = new Rect(origin, new Size(PlayerView.ActualWidth, PlayerView.ActualHeight));

        if (rect.Contains(clickPt))
            _vm.PlayPauseCommand.Execute(null);

        return IntPtr.Zero;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm != null && _vmPropertyChangedHandler != null)
            _vm.PropertyChanged -= _vmPropertyChangedHandler;

        if (e.NewValue is MainViewModel vm)
        {
            _vm = vm;
            vm.VideoView = PlayerView;
            PlayerView.Background = Brushes.Black;
            PlayerView.Visibility = Visibility.Hidden;
            Mixcut.FFmpeg.VideoPipelineLog.Write("PreviewPanel.MediaPlayer.attach.start", $"hasMediaPlayer={vm.MediaPlayer != null}");
            PlayerView.MediaPlayer = vm.MediaPlayer;
            Mixcut.FFmpeg.VideoPipelineLog.Write("PreviewPanel.MediaPlayer.attach.done", $"hasMediaPlayer={PlayerView.MediaPlayer != null}");
            _vmPropertyChangedHandler = (_, args) => OnViewModelPropertyChanged(vm, args);
            vm.PropertyChanged += _vmPropertyChangedHandler;
            SyncPreviewSurfaceVisibility(vm);
            UpdatePreviewTrackZoomLayout();
            UpdatePreviewTrackProgressIndicator();
        }
    }

    private void OnViewModelPropertyChanged(MainViewModel vm, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainViewModel.HasPreviewMedia) ||
            args.PropertyName == nameof(MainViewModel.ShowVideoSurface))
        {
            SyncPreviewSurfaceVisibility(vm);
        }

        if (args.PropertyName == nameof(MainViewModel.PreviewTrackZoomFactor) ||
            args.PropertyName == nameof(MainViewModel.PreviewTrackFrameDensityFactor) ||
            args.PropertyName == nameof(MainViewModel.DurationSeconds) ||
            args.PropertyName == nameof(MainViewModel.HasPreviewTrackMedia))
        {
            UpdatePreviewTrackZoomLayout(scrollToPosition: true);
        }

        if (args.PropertyName == nameof(MainViewModel.PositionSeconds) ||
            args.PropertyName == nameof(MainViewModel.DurationSeconds) ||
            args.PropertyName == nameof(MainViewModel.HasPreviewTrackMedia) ||
            args.PropertyName == nameof(MainViewModel.PreviewTrackFilmstripPath) ||
            args.PropertyName == nameof(MainViewModel.PreviewTrackZoomFactor))
        {
            UpdatePreviewTrackProgressIndicator();
        }
    }

    private void SyncPreviewSurfaceVisibility(MainViewModel vm)
    {
        var shouldShowVideoSurface = vm.HasPreviewMedia && vm.ShowVideoSurface;
        PlayerView.Visibility = shouldShowVideoSurface ? Visibility.Visible : Visibility.Hidden;
        PreviewEmptyGuide.Visibility = shouldShowVideoSurface ? Visibility.Collapsed : Visibility.Visible;
        if (PlayerView.Visibility != _lastPlayerVisibility || PreviewEmptyGuide.Visibility != _lastGuideVisibility)
        {
            _lastPlayerVisibility = PlayerView.Visibility;
            _lastGuideVisibility = PreviewEmptyGuide.Visibility;
            Mixcut.FFmpeg.VideoPipelineLog.Write(
                "PreviewPanel.SurfaceVisibility.changed",
                $"player={PlayerView.Visibility} guide={PreviewEmptyGuide.Visibility} hasPreview={vm.HasPreviewMedia} showVideo={vm.ShowVideoSurface}");
        }
    }

    /// <summary>Win32 消息钩子已处理点击事件，此方法不再需要但保留以备他用</summary>
    private void VideoSurface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm?.PlayPauseCommand.CanExecute(null) == true)
            _vm.PlayPauseCommand.Execute(null);
    }

    // ==================== 视频显示模式 ====================

    /// <summary>铺满 — 视频区域占满可用空间（默认）</summary>
    private void BtnFill_Click(object sender, RoutedEventArgs e) => ApplyDisplayMode(0);

    /// <summary>自适应 — 视频区域均衡分配</summary>
    private void BtnFit_Click(object sender, RoutedEventArgs e) => ApplyDisplayMode(1);

    /// <summary>原比例 — 按视频原始宽高比压缩预览区高度</summary>
    private void BtnOriginal_Click(object sender, RoutedEventArgs e) => ApplyDisplayMode(2);

    private void ApplyDisplayMode(int mode)
    {
        var videoRow = RootGrid.RowDefinitions[1];
        var timelineRow = RootGrid.RowDefinitions[3];

        var buttons = new[] { BtnFill, BtnFit, BtnOriginal };
        var accentColor = (Color)ColorConverter.ConvertFromString("#1E3A5F");
        var accentFg = (Color)ColorConverter.ConvertFromString("#60A5FA");

        for (var i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] == null) continue;
            buttons[i].Background = i == mode
                ? new SolidColorBrush(accentColor)
                : Brushes.Transparent;
            buttons[i].Foreground = i == mode
                ? new SolidColorBrush(accentFg)
                : (Brush)Application.Current.Resources["TextSecondaryBrush"];
        }

        switch (mode)
        {
            case 0:
                videoRow.Height = new GridLength(3, GridUnitType.Star);
                videoRow.MinHeight = 220;
                timelineRow.Height = new GridLength(2, GridUnitType.Star);
                timelineRow.MinHeight = 200;
                break;
            case 1:
                videoRow.Height = new GridLength(2, GridUnitType.Star);
                videoRow.MinHeight = 180;
                timelineRow.Height = new GridLength(2, GridUnitType.Star);
                timelineRow.MinHeight = 200;
                break;
            case 2:
                videoRow.Height = new GridLength(3, GridUnitType.Star);
                videoRow.MinHeight = 120;
                timelineRow.Height = new GridLength(2, GridUnitType.Star);
                timelineRow.MinHeight = 220;
                break;
        }
    }

    private void ProgressSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null || ProgressSlider.Maximum <= 0) return;

        var slider = ProgressSlider;
        var pos = e.GetPosition(slider);
        var ratio = Math.Clamp(pos.X / slider.ActualWidth, 0, 1);
        var targetSeconds = slider.Minimum + ratio * (slider.Maximum - slider.Minimum);

        slider.Value = targetSeconds;
        _vm.PositionSeconds = targetSeconds;
        _vm.Seek(targetSeconds);
    }

    private void ProgressThumb_DragStarted(object sender, DragStartedEventArgs e)
    {
        _vm?.BeginUserSeek();
    }

    private void ProgressThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_vm == null) return;
        _vm.Seek(ProgressSlider.Value);
        _vm.EndUserSeek();
    }

    private void PreviewTrackViewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var now = Environment.TickCount64;
        if (now - _lastSizeLogMs >= 1000)
        {
            _lastSizeLogMs = now;
            Mixcut.FFmpeg.VideoPipelineLog.Write(
                "PreviewPanel.TrackViewport.size",
                $"old={e.PreviousSize.Width:F0}x{e.PreviousSize.Height:F0} new={e.NewSize.Width:F0}x{e.NewSize.Height:F0}");
        }
        UpdatePreviewTrackZoomLayout();
        UpdatePreviewTrackProgressIndicator();
    }

    private void PreviewTrackScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.HorizontalChange == 0 && e.ExtentWidthChange == 0 && e.ViewportWidthChange == 0)
            return;

        PreviewTrackTicksScrollViewer.ScrollToHorizontalOffset(e.HorizontalOffset);
    }

    private void PreviewTrackViewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null || !_vm.HasPreviewTrackMedia || _vm.DurationSeconds <= 0)
            return;

        var pos = e.GetPosition(PreviewTrackViewport);
        var ratio = Math.Clamp(pos.X / Math.Max(1, PreviewTrackViewport.ActualWidth), 0, 1);
        var targetSeconds = ratio * _vm.DurationSeconds;

        Mixcut.FFmpeg.VideoPipelineLog.Write(
            "PreviewPanel.TrackViewport.seek-click",
            $"x={pos.X:F0} width={PreviewTrackViewport.ActualWidth:F0} target={targetSeconds:F2} duration={_vm.DurationSeconds:F2}");
        _vm.PositionSeconds = targetSeconds;
        _vm.Seek(targetSeconds);
        e.Handled = true;
    }

    private void PreviewTrackViewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_vm == null || !_vm.HasPreviewTrackMedia)
            return;

        if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control)
            return;

        var delta = e.Delta > 0 ? 0.1 : -0.1;
        _vm.PreviewTrackZoomFactor =
            PreviewTrackLayoutHelper.NormalizeTimelineZoomFactor(_vm.PreviewTrackZoomFactor + delta);
        e.Handled = true;
    }

    private void UpdatePreviewTrackProgressIndicator()
    {
        if (_vm == null)
            return;

        var isVisible = _vm.HasPreviewTrackMedia &&
                        PreviewTrackCanvas.ActualWidth > 0 &&
                        PreviewTrackCanvas.ActualHeight > 0;
        var visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
        PreviewProgressIndicator.Visibility = visibility;
        PreviewProgressHandle.Visibility = visibility;
        PreviewProgressLabel.Visibility = visibility;
        if (!isVisible)
            return;

        var ratio = Math.Clamp(_vm.PreviewTrackProgressRatio, 0, 1);
        var width = PreviewTrackCanvas.ActualWidth;
        var height = PreviewTrackCanvas.ActualHeight;
        var x = ratio * width;

        PreviewProgressIndicator.Height = height;
        Canvas.SetLeft(PreviewProgressIndicator, Math.Clamp(x, 0, Math.Max(0, width - PreviewProgressIndicator.Width)));
        Canvas.SetTop(PreviewProgressIndicator, 0);

        Canvas.SetLeft(PreviewProgressHandle, Math.Clamp(x - PreviewProgressHandle.Width / 2, 0, Math.Max(0, width - PreviewProgressHandle.Width)));
        Canvas.SetTop(PreviewProgressHandle, 2);

        var labelWidth = Math.Max(PreviewProgressLabel.ActualWidth, 44);
        Canvas.SetLeft(PreviewProgressLabel, Math.Clamp(x - labelWidth / 2, 0, Math.Max(0, width - labelWidth)));
        Canvas.SetTop(PreviewProgressLabel, 16);
    }

    private void UpdatePreviewTrackZoomLayout(bool scrollToPosition = false)
    {
        if (_vm == null)
            return;

        var viewportWidth = PreviewTrackScrollViewer.ViewportWidth;
        if (viewportWidth <= 0)
            viewportWidth = Math.Max(0, PreviewTrackScrollViewer.ActualWidth);
        if (viewportWidth <= 0)
            return;

        var duration = Math.Max(_vm.DurationSeconds, 1);
        var contentWidth = PreviewTrackLayoutHelper.ComputePreviewTrackContentWidth(
            viewportWidth,
            duration,
            _vm.PreviewTrackFrameDensityFactor,
            _vm.PreviewTrackZoomFactor);

        PreviewTrackCanvas.Width = contentWidth;
        PreviewTrackTicksCanvas.Width = contentWidth;
        if (Math.Abs(_vm.PreviewTrackContentWidth - contentWidth) > 0.5)
            _vm.PreviewTrackContentWidth = Math.Round(contentWidth);
        if (scrollToPosition)
            ScrollPreviewTrackToCurrentPosition();
    }

    private void ScrollPreviewTrackToCurrentPosition()
    {
        if (_vm == null || PreviewTrackScrollViewer.ViewportWidth <= 0 || PreviewTrackCanvas.Width <= 0)
            return;

        var ratio = Math.Clamp(_vm.PreviewTrackProgressRatio, 0, 1);
        var targetCenter = ratio * PreviewTrackCanvas.Width;
        var targetOffset = Math.Clamp(
            targetCenter - PreviewTrackScrollViewer.ViewportWidth / 2,
            0,
            Math.Max(0, PreviewTrackCanvas.Width - PreviewTrackScrollViewer.ViewportWidth));

        PreviewTrackScrollViewer.ScrollToHorizontalOffset(targetOffset);
        PreviewTrackTicksScrollViewer.ScrollToHorizontalOffset(targetOffset);
    }
}
