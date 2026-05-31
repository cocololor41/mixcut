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

        // lParam 是相对于 UserControl 窗口的客户端坐标
        var x = lParam.ToInt32() & 0xFFFF;
        var y = (lParam.ToInt32() >> 16) & 0xFFFF;
        var clickPt = new Point(x, y);

        // PlayerView 在 UserControl 内的偏移
        var origin = PlayerView.TranslatePoint(new Point(0, 0), this);
        var rect = new Rect(origin, new Size(PlayerView.ActualWidt