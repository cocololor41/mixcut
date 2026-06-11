using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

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

        if (IsInteractiveTitleBarElement(e.OriginalSource as DependencyObject))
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

    private bool IsInteractiveTitleBarElement(DependencyObject? source)
    {
        for (var current = source; current != null && current != this; current = GetParent(current))
        {
            if (current is ButtonBase or ComboBox or Selector or TextBoxBase or PasswordBox or Slider or ScrollBar)
                return true;
        }

        return false;
    }

    private static DependencyObject? GetParent(DependencyObject current)
    {
        return current switch
        {
            Visual => VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current),
            FrameworkContentElement frameworkContentElement => frameworkContentElement.Parent,
            ContentElement contentElement => ContentOperations.GetParent(contentElement) ?? LogicalTreeHelper.GetParent(contentElement),
            _ => LogicalTreeHelper.GetParent(current)
        };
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
