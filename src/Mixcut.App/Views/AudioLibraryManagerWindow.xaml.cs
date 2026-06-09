using System.Windows;

namespace Mixcut.App.Views;

public partial class AudioLibraryManagerWindow : Window
{
    public AudioLibraryManagerWindow()
    {
        InitializeComponent();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
