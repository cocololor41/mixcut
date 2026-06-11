using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Win32;
using Mixcut.App.ViewModels;
using Mixcut.Core.Models;

namespace Mixcut.App.Views;

public partial class MaterialLibraryPane : UserControl
{
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".aac", ".m4a", ".flac", ".ogg"
    };

    public MaterialLibraryPane()
    {
        InitializeComponent();
    }

    public void FocusAudioSection()
    {
        if (AudioMaterialsTab != null)
            AudioMaterialsTab.IsSelected = true;

        FocusWorkbenchSection(AudioMaterialsSection);
    }

    private void ImportMaterialsButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        var dialog = new OpenFileDialog
        {
            Title = "选择视频或音频素材",
            Filter = "媒体文件|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.mp3;*.wav;*.aac;*.m4a;*.flac;*.ogg|视频文件|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v|音频文件|*.mp3;*.wav;*.aac;*.m4a;*.flac;*.ogg|所有文件|*.*",
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true || dialog.FileNames.Length == 0)
            return;

        var selectedFiles = dialog.FileNames;
        var hasAudioFiles = selectedFiles.Any(path => AudioExtensions.Contains(System.IO.Path.GetExtension(path)));

        viewModel.ImportMaterialsFromPaths(selectedFiles);

        if (hasAudioFiles)
            FocusAudioSection();
    }

    private void MaterialListBoxItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsInteractiveChild(e.OriginalSource as DependencyObject))
            return;

        if (DataContext is not MainViewModel viewModel)
            return;

        if (sender is FrameworkElement { DataContext: MediaInfo media })
        {
            viewModel.SelectedVideoMaterial = media;
            viewModel.PlayVideoMaterial(media);
            return;
        }

        if (sender is FrameworkElement { DataContext: AudioAsset audio })
        {
            viewModel.SelectedAudioMaterial = audio;
            viewModel.PlayAudioMaterial(audio);
        }
    }

    private void MaterialListBoxItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInteractiveChild(e.OriginalSource as DependencyObject))
            return;

        if (DataContext is not MainViewModel viewModel)
            return;

        if (sender is not ListBoxItem item)
            return;

        item.IsSelected = true;
        item.Focus();

        if (item.DataContext is MediaInfo media)
        {
            if (!ReferenceEquals(viewModel.SelectedVideoMaterial, media))
                viewModel.SelectedVideoMaterial = media;
            return;
        }

        if (item.DataContext is AudioAsset audio &&
            !ReferenceEquals(viewModel.SelectedAudioMaterial, audio))
        {
            viewModel.SelectedAudioMaterial = audio;
        }
    }

    private static void FocusWorkbenchSection(FrameworkElement target)
    {
        target.BringIntoView();
        target.Focus();
    }

    private static bool IsInteractiveChild(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is ButtonBase or TextBox or ComboBox)
                return true;

            source = LogicalTreeHelper.GetParent(source)
                     ?? (source is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                         ? System.Windows.Media.VisualTreeHelper.GetParent(source)
                         : null);
        }

        return false;
    }
}
