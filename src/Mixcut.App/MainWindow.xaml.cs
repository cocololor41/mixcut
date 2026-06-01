using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Mixcut.App.ViewModels;

namespace Mixcut.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        SetWindowIcon();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        StateChanged += (_, _) => UpdateWindowControlGlyph();
        UpdateWindowControlGlyph();

        Closing += OnMainWindowClosing;
    }

    private void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _viewModel.Dispose();
    }

    private void SetWindowIcon()
    {
        try
        {
            using var stream = Application.GetResourceStream(
                new Uri("pack://application:,,,/mixcut.ico")).Stream;
            Icon = BitmapFrame.Create(stream);
        }
        catch { /* 图标加载失败不阻塞启动 */ }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        if (e.ClickCount == 2)
        {
            ToggleWindowState();
            return;
        }

        DragMove();
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void ToggleMaximizeWindow_Click(object sender, RoutedEventArgs e)
    {
        ToggleWindowState();
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToggleWindowState()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void UpdateWindowControlGlyph()
    {
        TitleBarMaximizeGlyph.Text = WindowState == WindowState.Maximized ? "" : "";
    }
}
