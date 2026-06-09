using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Mixcut.App.Views;

public partial class WorkbenchTopBar : UserControl
{
    public WorkbenchTopBar()
    {
        InitializeComponent();
    }

    public void UpdateWindowControlGlyph(WindowState state)
    {
        TitleBarMaximizeGlyph.Text = state == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        var window = Window.GetWindow(this);
        if (window == null)
            return;

        if (e.ClickCount == 2)
        {
            ToggleWindowState(window);
            return;
        }

        window.DragMove();
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is { } window)
            window.WindowState = WindowState.Minimized;
    }

    private void ToggleMaximizeWindow_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is { } window)
            ToggleWindowState(window);
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e)
    {
        Window.GetWindow(this)?.Close();
    }

    private static void ToggleWindowState(Window window)
    {
        window.WindowState = window.WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }
}
