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
        _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
        _hwndSource?.AddHook(WndProc);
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
        if (e.NewValue is MainViewModel vm)
        {
            _vm = vm;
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

        for (int i = 0; i < buttons.Length; i++)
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
            case 0: // 铺满
                videoRow.Height = new GridLength(3, GridUnitType.Star);
                videoRow.MinHeight = 220;
                timelineRow.Height = new GridLength(2, GridUnitType.Star);
                timelineRow.MinHeight = 200;
                break;
            case 1: // 自适应
                videoRow.Height = new GridLength(2, GridUnitType.Star);
                videoRow.MinHeight = 180;
                timelineRow.Height = new GridLength(2, GridUnitType.Star);
                timelineRow.MinHeight = 200;
                break;
            case 2: // 原比例 — 给时间轴更多空间，避免底部轨道被裁切
                videoRow.Height = new GridLength(3, GridUnitType.Star);
                videoRow.MinHeight = 120;
                timelineRow.Height = new GridLength(2, GridUnitType.Star);
                timelineRow.MinHeight = 220;
                break;
        }
    }

    /// <summary>
    /// 点击进度条轨道跳转 — 从鼠标位置计算目标时间直接 seek。
    /// </summary>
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

    /// <summary>进度条 Thumb 开始拖拽——暂停 VLC 时间同步，滑块自由移动不做 seek</summary>
    private void ProgressThumb_DragStarted(object sender, DragStartedEventArgs e)
    {
        _vm?.BeginUserSeek();
    }

    /// <summary>进度条 Thumb 松手——单次 seek 到最终位置，恢复 VLC 时间同步</summary>
    private void ProgressThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_vm == null) return;
        _vm.Seek(ProgressSlider.Value);
        _vm.EndUserSeek();
    }
}
