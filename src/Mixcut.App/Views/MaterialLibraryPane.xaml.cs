using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Mixcut.App.ViewModels;
using Mixcut.Core.Models;

namespace Mixcut.App.Views;

public partial class MaterialLibraryPane : UserControl
{
    public MaterialLibraryPane()
    {
        InitializeComponent();
    }

    public void FocusAudioSection()
    {
        FocusWorkbenchSection(AudioMaterialsSection);
    }

    private void ImportMaterialsButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.ContextMenu == null)
            return;

        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.IsOpen = true;
    }

    private void VideoMaterialCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        if (sender is FrameworkElement { DataContext: MediaInfo media })
        {
            viewModel.SelectedVideoMaterial = media;
            if (e.ClickCount >= 2)
                viewModel.PlayVideoMaterial(media);
        }
    }

    private void AudioMaterialCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel viewModel &&
            sender is FrameworkElement { DataContext: AudioAsset audio } &&
            e.ClickCount >= 2)
        {
            viewModel.PlayAudioMaterial(audio);
        }
    }

    private static void FocusWorkbenchSection(FrameworkElement target)
    {
        target.BringIntoView();
        target.Focus();
    }
}
