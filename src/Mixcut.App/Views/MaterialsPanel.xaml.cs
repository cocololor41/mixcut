using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Mixcut.App.ViewModels;
using Mixcut.Core.Models;

namespace Mixcut.App.Views;

public partial class MaterialsPanel : UserControl
{
    public MaterialsPanel()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is MainViewModel vm)
        {
            vm.PropertyChanged += (s, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.HasVideoMaterials))
                {
                    VideoEmptyGuide.Visibility = vm.HasVideoMaterials ? Visibility.Collapsed : Visibility.Visible;
                    VideoGrid.Visibility = vm.HasVideoMaterials ? Visibility.Visible : Visibility.Collapsed;
                }
                if (args.PropertyName == nameof(MainViewModel.HasAudioMaterials))
                {
                    AudioEmptyGuide.Visibility = vm.HasAudioMaterials ? Visibility.Collapsed : Visibility.Visible;
                    AudioGrid.Visibility = vm.HasAudioMaterials ? Visibility.Visible : Visibility.Collapsed;
                }
            };
        }
    }

    private void VideoArea_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void VideoArea_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && DataContext is MainViewModel vm)
            vm.ImportFromDrop(files);
    }

    private void PanelArea_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;
        if (DataContext is not MainViewModel vm)
            return;

        var videoExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v" };
        var audioExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".mp3", ".wav", ".aac", ".m4a", ".flac", ".ogg" };

        var videoFiles = files.Where(f => videoExts.Contains(Path.GetExtension(f))).ToArray();
        var audioFiles = files.Where(f => audioExts.Contains(Path.GetExtension(f))).ToArray();

        if (videoFiles.Length > 0)
        {
            VideoTab.IsSelected = true;
            vm.ImportFromDrop(videoFiles);
        }

        if (audioFiles.Length > 0)
        {
            if (videoFiles.Length == 0)
                AudioTab.IsSelected = true;
            vm.ImportAudioFromDrop(audioFiles);
        }
    }

    private void AudioArea_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && DataContext is MainViewModel vm)
            vm.ImportAudioFromDrop(files);
    }

    private void VideoGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (VideoGrid.SelectedItem is MediaInfo media && DataContext is MainViewModel vm)
            vm.PlayVideoMaterial(media);
    }

    private void AudioGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AudioGrid.SelectedItem is AudioAsset audio && DataContext is MainViewModel vm)
            vm.PlayAudioMaterial(audio);
    }
}
