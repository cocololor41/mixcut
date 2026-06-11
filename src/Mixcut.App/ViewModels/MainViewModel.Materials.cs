using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Services.Analysis;
using Mixcut.Infrastructure.Logging;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel
{
    private const string FavoriteVideoMaterialsSettingKey = "FavoriteVideoMaterialPaths";
    private const string FavoriteAudioMaterialsSettingKey = "FavoriteAudioMaterialPaths";

    [ObservableProperty]
    private ObservableCollection<AudioAsset> _audioMaterials = new();

    [ObservableProperty]
    private bool _hasAudioMaterials;

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".aac", ".m4a", ".flac", ".ogg"
    };

    public bool ShowVideoMaterialSection => MaterialKindFilterIndex != 2;

    public bool ShowAudioMaterialSection => MaterialKindFilterIndex != 1;

    public bool HasFilteredVideoMaterials => FilteredVideoMaterials.Count > 0;

    public bool HasFilteredAudioMaterials => FilteredAudioMaterials.Count > 0;

    public bool IsMaterialCardView => MaterialViewModeIndex == 0;

    public bool IsMaterialListView => MaterialViewModeIndex == 1;

    public bool ShowFilteredVideoMaterialCards => HasFilteredVideoMaterials && IsMaterialCardView;

    public bool ShowFilteredVideoMaterialList => HasFilteredVideoMaterials && IsMaterialListView;

    public bool ShowFilteredAudioMaterialCards => HasFilteredAudioMaterials && IsMaterialCardView;

    public bool ShowFilteredAudioMaterialList => HasFilteredAudioMaterials && IsMaterialListView;

    public bool ShowVideoMaterialNoResults => ShowVideoMaterialSection && !HasFilteredVideoMaterials;

    public bool ShowAudioMaterialNoResults => ShowAudioMaterialSection && !HasFilteredAudioMaterials;

    public bool HasMaterialImportFeedback => MaterialImportFeedbackItems.Count > 0;

    public int MissingMaterialReferenceCount =>
        VideoMaterials.Count(IsMissingVideoMaterial) + AudioMaterials.Count(IsMissingAudioMaterial);

    public bool HasMissingMaterialReferences => MissingMaterialReferenceCount > 0;

    public string MissingMaterialReferenceText => HasMissingMaterialReferences
        ? $"发现 {MissingMaterialReferenceCount} 个文件缺失的素材引用"
        : "当前素材引用正常";

    public string MaterialImportFeedbackSummaryText => BuildMaterialImportFeedbackSummaryText();

    public string VideoMaterialEmptyText => string.IsNullOrWhiteSpace(MaterialSearchText)
        ? "还没有导入视频素材"
        : "没有匹配的视频素材";

    public string AudioMaterialEmptyText => string.IsNullOrWhiteSpace(MaterialSearchText)
        ? "还没有导入音频素材"
        : "没有匹配的音频素材";

    public string MaterialFilterSummaryText => BuildMaterialFilterSummaryText();

    private void AttachMaterialCollectionObservers()
    {
        VideoMaterials.CollectionChanged += OnMaterialCollectionChanged;
        AudioMaterials.CollectionChanged += OnMaterialCollectionChanged;
        MaterialImportFeedbackItems.CollectionChanged += OnMaterialImportFeedbackCollectionChanged;
        ApplyMaterialFavoriteState();
        RefreshFilteredMaterials();
        RefreshMaterialImportFeedbackState();
        RefreshMissingMaterialReferenceState();
    }

    private void DetachMaterialCollectionObservers()
    {
        VideoMaterials.CollectionChanged -= OnMaterialCollectionChanged;
        AudioMaterials.CollectionChanged -= OnMaterialCollectionChanged;
        MaterialImportFeedbackItems.CollectionChanged -= OnMaterialImportFeedbackCollectionChanged;
    }

    partial void OnVideoMaterialsChanged(ObservableCollection<MediaInfo>? oldValue, ObservableCollection<MediaInfo> newValue)
    {
        if (oldValue != null)
            oldValue.CollectionChanged -= OnMaterialCollectionChanged;

        newValue.CollectionChanged += OnMaterialCollectionChanged;
        HasVideoMaterials = newValue.Count > 0;
        RefreshMissingMaterialReferenceState();
        RefreshFilteredMaterials();
        NotifyAnalysisQueueUserStatusChanged();
    }

    partial void OnAudioMaterialsChanged(ObservableCollection<AudioAsset>? oldValue, ObservableCollection<AudioAsset> newValue)
    {
        if (oldValue != null)
            oldValue.CollectionChanged -= OnMaterialCollectionChanged;

        newValue.CollectionChanged += OnMaterialCollectionChanged;
        HasAudioMaterials = newValue.Count > 0;
        RefreshMissingMaterialReferenceState();
        RefreshFilteredMaterials();
    }

    private void OnMaterialCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        ApplyMaterialFavoriteState();
        HasVideoMaterials = VideoMaterials.Count > 0;
        HasAudioMaterials = AudioMaterials.Count > 0;
        RefreshMissingMaterialReferenceState();
        RefreshFilteredMaterials();
        NotifyAnalysisQueueUserStatusChanged();
    }

    partial void OnMaterialImportFeedbackItemsChanged(
        ObservableCollection<MaterialImportFeedbackItem>? oldValue,
        ObservableCollection<MaterialImportFeedbackItem> newValue)
    {
        if (oldValue != null)
            oldValue.CollectionChanged -= OnMaterialImportFeedbackCollectionChanged;

        newValue.CollectionChanged += OnMaterialImportFeedbackCollectionChanged;
        RefreshMaterialImportFeedbackState();
    }

    private void OnMaterialImportFeedbackCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshMaterialImportFeedbackState();
    }

    private void RefreshMaterialImportFeedbackState()
    {
        OnPropertyChanged(nameof(HasMaterialImportFeedback));
        OnPropertyChanged(nameof(MaterialImportFeedbackSummaryText));
    }

    private void RefreshMissingMaterialReferenceState()
    {
        OnPropertyChanged(nameof(MissingMaterialReferenceCount));
        OnPropertyChanged(nameof(HasMissingMaterialReferences));
        OnPropertyChanged(nameof(MissingMaterialReferenceText));
        ClearMissingMaterialsCommand.NotifyCanExecuteChanged();
        RelocateMissingMaterialCommand.NotifyCanExecuteChanged();
    }

    private string BuildMaterialImportFeedbackSummaryText()
    {
        var count = MaterialImportFeedbackItems.Count;
        if (count == 0)
            return "暂无导入问题";

        var latest = MaterialImportFeedbackItems[0];
        return count == 1
            ? $"{latest.KindText} · {latest.Reason}"
            : $"{count} 条导入反馈，最近：{latest.KindText} · {latest.Reason}";
    }

    [RelayCommand]
    private void ClearMaterialImportFeedback()
    {
        MaterialImportFeedbackItems.Clear();
    }

    private bool CanClearMissingMaterials() => HasMissingMaterialReferences;

    [RelayCommand(CanExecute = nameof(CanClearMissingMaterials))]
    private void ClearMissingMaterials()
    {
        var missingVideos = VideoMaterials.Where(IsMissingVideoMaterial).ToList();
        var missingAudios = AudioMaterials.Where(IsMissingAudioMaterial).ToList();
        if (missingVideos.Count == 0 && missingAudios.Count == 0)
        {
            RefreshMissingMaterialReferenceState();
            return;
        }

        foreach (var item in missingVideos)
        {
            UpdateFavoriteSet(_favoriteVideoMaterialKeys, item.Path, isFavorite: false);
            VideoMaterials.Remove(item);
        }

        foreach (var item in missingAudios)
        {
            UpdateFavoriteSet(_favoriteAudioMaterialKeys, item.LocalPath, isFavorite: false);
            AudioMaterials.Remove(item);
        }

        SaveFavoriteSet(FavoriteVideoMaterialsSettingKey, _favoriteVideoMaterialKeys);
        SaveFavoriteSet(FavoriteAudioMaterialsSettingKey, _favoriteAudioMaterialKeys);
        HasVideoMaterials = VideoMaterials.Count > 0;
        HasAudioMaterials = AudioMaterials.Count > 0;
        RefreshMissingMaterialReferenceState();
        RefreshFilteredMaterials();
        RefreshCapacityEstimate();
        Log($"已清理缺失素材引用: 视频 {missingVideos.Count} 个，音频 {missingAudios.Count} 个");
    }

    private bool CanRelocateMissingMaterial(object? material)
    {
        if (material is MediaInfo video)
            return IsMissingVideoMaterial(video);
        if (material is AudioAsset audio)
            return IsMissingAudioMaterial(audio);

        return HasMissingMaterialReferences;
    }

    [RelayCommand(CanExecute = nameof(CanRelocateMissingMaterial))]
    private async Task RelocateMissingMaterial(object? material)
    {
        var target = ResolveMissingMaterialTarget(material);
        if (target == null)
        {
            RefreshMissingMaterialReferenceState();
            return;
        }

        var isVideo = target is MediaInfo;
        var dlg = new OpenFileDialog
        {
            Title = isVideo ? "重新定位缺失视频素材" : "重新定位缺失音频素材",
            Filter = isVideo
                ? "视频文件|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v|所有文件|*.*"
                : "音频文件|*.mp3;*.wav;*.aac;*.m4a;*.flac;*.ogg|所有文件|*.*",
            Multiselect = false,
            InitialDirectory = ResolveRelocateInitialDirectory(target)
        };

        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.FileName))
            return;

        var updated = TryRelocateMissingMaterialCore(target, dlg.FileName);
        if (!updated)
            return;

        if (target is MediaInfo video && IsFfprobeReady)
            await ProbeAndUpdateAsync(video).ConfigureAwait(false);
        else if (target is AudioAsset audio)
        {
            _ = GenerateWaveformAsync(audio);
            if (IsFfprobeReady)
                await ProbeAudioAsync(audio).ConfigureAwait(false);
        }
    }

    private object? ResolveMissingMaterialTarget(object? material)
    {
        if (material is MediaInfo video && IsMissingVideoMaterial(video))
            return video;
        if (material is AudioAsset audio && IsMissingAudioMaterial(audio))
            return audio;

        return VideoMaterials.FirstOrDefault(IsMissingVideoMaterial)
               ?? (object?)AudioMaterials.FirstOrDefault(IsMissingAudioMaterial);
    }

    private static string? ResolveRelocateInitialDirectory(object target)
    {
        var oldPath = target switch
        {
            MediaInfo video => video.Path,
            AudioAsset audio => audio.LocalPath,
            _ => string.Empty
        };

        if (string.IsNullOrWhiteSpace(oldPath))
            return null;

        try
        {
            var directory = Path.GetDirectoryName(oldPath);
            return !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory)
                ? directory
                : null;
        }
        catch
        {
            return null;
        }
    }

    private bool TryRelocateMissingMaterialCore(object material, string newPath)
    {
        if (material is MediaInfo video)
            return TryRelocateMissingVideoMaterial(video, newPath);
        if (material is AudioAsset audio)
            return TryRelocateMissingAudioMaterial(audio, newPath);

        return false;
    }

    private bool TryRelocateMissingVideoMaterial(MediaInfo material, string newPath)
    {
        if (!IsMissingVideoMaterial(material))
            return false;
        if (!TryValidateMaterialImportCandidate("视频", newPath, VideoExtensions, out var fileSize))
            return false;
        if (VideoMaterials.Any(item => !ReferenceEquals(item, material) &&
                                      string.Equals(item.Path, newPath, StringComparison.OrdinalIgnoreCase)))
        {
            AddMaterialImportFeedback("视频", newPath, "目标文件已在素材库中", "请选择另一个文件，或先移除重复素材引用。");
            return false;
        }

        var oldPath = material.Path;
        UpdateFavoriteSet(_favoriteVideoMaterialKeys, oldPath, isFavorite: false);
        material.Path = newPath;
        material.FileName = Path.GetFileName(newPath);
        material.FileSize = fileSize;
        material.ThumbnailPath = string.Empty;
        material.WaveformPath = string.Empty;
        material.AnalysisStatusText = "未分析";
        material.PrimaryCategory = "-";
        material.SemanticTagsPreview = "-";
        material.CategorySource = "-";
        material.CategoryConfidence = 0;
        material.ClusterId = -1;
        material.HasSpeech = false;
        material.HasProduct = false;
        material.HasTextOverlay = false;
        material.SemanticSummary = null;
        UpdateFavoriteSet(_favoriteVideoMaterialKeys, newPath, material.IsFavorite);
        SaveFavoriteSet(FavoriteVideoMaterialsSettingKey, _favoriteVideoMaterialKeys);
        RefreshMissingMaterialAfterRelocate();
        AddMaterialImportFeedback("视频", newPath, "缺失素材已重新定位", $"原引用 {ResolveMaterialFeedbackFileName(oldPath)} 已替换为 {Path.GetFileName(newPath)}。", "#3BD17F");
        Log($"已重新定位缺失视频素材: {ResolveMaterialFeedbackFileName(oldPath)} -> {newPath}");
        return true;
    }

    private bool TryRelocateMissingAudioMaterial(AudioAsset material, string newPath)
    {
        if (!IsMissingAudioMaterial(material))
            return false;
        if (!TryValidateMaterialImportCandidate("音频", newPath, AudioExtensions, out var fileSize))
            return false;
        if (AudioMaterials.Any(item => !ReferenceEquals(item, material) &&
                                      string.Equals(item.LocalPath, newPath, StringComparison.OrdinalIgnoreCase)))
        {
            AddMaterialImportFeedback("音频", newPath, "目标文件已在素材库中", "请选择另一个文件，或先移除重复音频引用。");
            return false;
        }

        var oldPath = material.LocalPath;
        UpdateFavoriteSet(_favoriteAudioMaterialKeys, oldPath, isFavorite: false);
        material.LocalPath = newPath;
        material.Title = Path.GetFileNameWithoutExtension(newPath);
        material.Format = Path.GetExtension(newPath).TrimStart('.');
        material.FileSizeBytes = fileSize;
        material.WaveformPath = null;
        UpdateFavoriteSet(_favoriteAudioMaterialKeys, newPath, material.IsFavorite);
        SaveFavoriteSet(FavoriteAudioMaterialsSettingKey, _favoriteAudioMaterialKeys);
        RefreshMissingMaterialAfterRelocate();
        AddMaterialImportFeedback("音频", newPath, "缺失素材已重新定位", $"原引用 {ResolveMaterialFeedbackFileName(oldPath)} 已替换为 {Path.GetFileName(newPath)}。", "#3BD17F");
        Log($"已重新定位缺失音频素材: {ResolveMaterialFeedbackFileName(oldPath)} -> {newPath}");
        return true;
    }

    private void RefreshMissingMaterialAfterRelocate()
    {
        HasVideoMaterials = VideoMaterials.Count > 0;
        HasAudioMaterials = AudioMaterials.Count > 0;
        RefreshMissingMaterialReferenceState();
        RefreshFilteredMaterials();
        RefreshCapacityEstimate();
        RefreshTimelinePresentation();
    }

    private static bool IsMissingVideoMaterial(MediaInfo item) =>
        string.IsNullOrWhiteSpace(item.Path) || !File.Exists(item.Path);

    private static bool IsMissingAudioMaterial(AudioAsset item) =>
        string.IsNullOrWhiteSpace(item.LocalPath) || !File.Exists(item.LocalPath);

    private void AddMaterialImportFeedback(
        string kindText,
        string pathOrName,
        string reason,
        string nextStep,
        string statusBrushHex = "#F3B94B")
    {
        var item = new MaterialImportFeedbackItem(
            kindText,
            ResolveMaterialFeedbackFileName(pathOrName),
            reason,
            nextStep,
            statusBrushHex);

        void AddItem()
        {
            MaterialImportFeedbackItems.Insert(0, item);
            while (MaterialImportFeedbackItems.Count > 12)
                MaterialImportFeedbackItems.RemoveAt(MaterialImportFeedbackItems.Count - 1);
        }

        var dispatcher = ResolveUiDispatcher();
        if (dispatcher.CheckAccess())
            AddItem();
        else
            _ = dispatcher.BeginInvoke((Action)AddItem);
    }

    private static string ResolveMaterialFeedbackFileName(string pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName))
            return "未知文件";

        try
        {
            var fileName = Path.GetFileName(pathOrName);
            return string.IsNullOrWhiteSpace(fileName) ? pathOrName : fileName;
        }
        catch
        {
            return pathOrName;
        }
    }

    private void RefreshFilteredMaterials()
    {
        var selectedVideoPath = SelectedVideoMaterial?.Path;
        var selectedAudioPath = SelectedAudioMaterial?.LocalPath;
        var query = MaterialSearchText?.Trim() ?? string.Empty;
        var videoItems = MaterialKindFilterIndex == 2
            ? Enumerable.Empty<MediaInfo>()
            : ApplyVideoMaterialSort(VideoMaterials.Where(item =>
                MatchesFavoriteFilter(item.IsFavorite) && MatchesVideoMaterial(item, query)));
        var audioItems = MaterialKindFilterIndex == 1
            ? Enumerable.Empty<AudioAsset>()
            : ApplyAudioMaterialSort(AudioMaterials.Where(item =>
                MatchesFavoriteFilter(item.IsFavorite) && MatchesAudioMaterial(item, query)));

        FilteredVideoMaterials = new ObservableCollection<MediaInfo>(videoItems);
        FilteredAudioMaterials = new ObservableCollection<AudioAsset>(audioItems);

        OnPropertyChanged(nameof(ShowVideoMaterialSection));
        OnPropertyChanged(nameof(ShowAudioMaterialSection));
        OnPropertyChanged(nameof(HasFilteredVideoMaterials));
        OnPropertyChanged(nameof(HasFilteredAudioMaterials));
        FavoriteFilteredMaterialsCommand.NotifyCanExecuteChanged();
        UnfavoriteFilteredMaterialsCommand.NotifyCanExecuteChanged();
        AppendSemanticTagsToFilteredMaterialsCommand.NotifyCanExecuteChanged();
        ClearSemanticTagsFromFilteredMaterialsCommand.NotifyCanExecuteChanged();
        RefreshMaterialViewModeState();
        RefreshMaterialPresentationState();
        OnPropertyChanged(nameof(MaterialFilterSummaryText));
        RestoreMaterialSelections(selectedVideoPath, selectedAudioPath);
    }

    private void RestoreMaterialSelections(string? selectedVideoPath, string? selectedAudioPath)
    {
        var nextSelectedVideo = FindVideoMaterialByPath(FilteredVideoMaterials, selectedVideoPath);
        var nextSelectedAudio = FindAudioMaterialByPath(FilteredAudioMaterials, selectedAudioPath);

        if (!ReferenceEquals(SelectedVideoMaterial, nextSelectedVideo))
            SelectedVideoMaterial = nextSelectedVideo;

        if (!ReferenceEquals(SelectedAudioMaterial, nextSelectedAudio))
            SelectedAudioMaterial = nextSelectedAudio;
    }

    private static MediaInfo? FindVideoMaterialByPath(IEnumerable<MediaInfo> items, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        return items.FirstOrDefault(item =>
            string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    private static AudioAsset? FindAudioMaterialByPath(IEnumerable<AudioAsset> items, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        return items.FirstOrDefault(item =>
            string.Equals(item.LocalPath, path, StringComparison.OrdinalIgnoreCase));
    }

    private MediaInfo? ResolveActiveVideoMaterial(MediaInfo? media = null)
    {
        if (media != null)
            return media;

        if (SelectedVideoMaterial != null)
            return SelectedVideoMaterial;

        if (!string.IsNullOrWhiteSpace(_currentMediaPath))
        {
            var previewMaterial = VideoMaterials.FirstOrDefault(item =>
                string.Equals(item.Path, _currentMediaPath, StringComparison.OrdinalIgnoreCase));
            if (previewMaterial != null)
                return previewMaterial;
        }

        return null;
    }

    private void RefreshMaterialViewModeState()
    {
        OnPropertyChanged(nameof(IsMaterialCardView));
        OnPropertyChanged(nameof(IsMaterialListView));
        OnPropertyChanged(nameof(ShowFilteredVideoMaterialCards));
        OnPropertyChanged(nameof(ShowFilteredVideoMaterialList));
        OnPropertyChanged(nameof(ShowFilteredAudioMaterialCards));
        OnPropertyChanged(nameof(ShowFilteredAudioMaterialList));
    }

    private void RefreshMaterialPresentationState()
    {
        OnPropertyChanged(nameof(ShowVideoMaterialNoResults));
        OnPropertyChanged(nameof(ShowAudioMaterialNoResults));
        OnPropertyChanged(nameof(VideoMaterialEmptyText));
        OnPropertyChanged(nameof(AudioMaterialEmptyText));
    }

    private string BuildMaterialFilterSummaryText()
    {
        var visibleKinds = MaterialKindFilterIndex switch
        {
            1 => "视频",
            2 => "音频",
            _ => "全部"
        };
        var queryText = string.IsNullOrWhiteSpace(MaterialSearchText) ? "未搜索" : $"搜索“{MaterialSearchText.Trim()}”";
        var favoriteText = MaterialFavoriteFilterIndex switch
        {
            1 => "只看收藏",
            2 => "只看未收藏",
            _ => "全部收藏状态"
        };
        var sortText = MaterialSortModeIndex >= 0 && MaterialSortModeIndex < MaterialSortModeNames.Count
            ? MaterialSortModeNames[MaterialSortModeIndex]
            : MaterialSortModeNames[0];
        return $"{visibleKinds} · {favoriteText} · 排序：{sortText} · {queryText} · 视频 {FilteredVideoMaterials.Count}/{VideoMaterials.Count} · 音频 {FilteredAudioMaterials.Count}/{AudioMaterials.Count}";
    }

    private bool MatchesFavoriteFilter(bool isFavorite) => MaterialFavoriteFilterIndex switch
    {
        1 => isFavorite,
        2 => !isFavorite,
        _ => true
    };

    private IEnumerable<MediaInfo> ApplyVideoMaterialSort(IEnumerable<MediaInfo> items) => MaterialSortModeIndex switch
    {
        1 => items
            .OrderByDescending(item => item.IsFavorite)
            .ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase),
        2 => items
            .OrderBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase),
        3 => items
            .OrderByDescending(item => item.Duration)
            .ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase),
        4 => items
            .OrderByDescending(item => item.ImportedAt)
            .ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase),
        _ => items
    };

    private IEnumerable<AudioAsset> ApplyAudioMaterialSort(IEnumerable<AudioAsset> items) => MaterialSortModeIndex switch
    {
        1 => items
            .OrderByDescending(item => item.IsFavorite)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.LocalPath, StringComparer.OrdinalIgnoreCase),
        2 => items
            .OrderBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.LocalPath, StringComparer.OrdinalIgnoreCase),
        3 => items
            .OrderByDescending(item => item.Duration)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.LocalPath, StringComparer.OrdinalIgnoreCase),
        4 => items
            .OrderByDescending(item => item.ImportedAt)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.LocalPath, StringComparer.OrdinalIgnoreCase),
        _ => items
    };

    [RelayCommand]
    private void ToggleVideoMaterialFavorite(MediaInfo? material)
    {
        if (material == null)
            return;

        material.IsFavorite = !material.IsFavorite;
        UpdateFavoriteSet(_favoriteVideoMaterialKeys, material.Path, material.IsFavorite);
        SaveFavoriteSet(FavoriteVideoMaterialsSettingKey, _favoriteVideoMaterialKeys);
        RefreshFilteredMaterials();
        Log(material.IsFavorite
            ? $"已收藏视频素材: {material.FileName}"
            : $"已取消收藏视频素材: {material.FileName}");
    }

    [RelayCommand]
    private void ToggleAudioMaterialFavorite(AudioAsset? audio)
    {
        if (audio == null)
            return;

        audio.IsFavorite = !audio.IsFavorite;
        UpdateFavoriteSet(_favoriteAudioMaterialKeys, audio.LocalPath, audio.IsFavorite);
        SaveFavoriteSet(FavoriteAudioMaterialsSettingKey, _favoriteAudioMaterialKeys);
        RefreshFilteredMaterials();
        Log(audio.IsFavorite
            ? $"已收藏音频素材: {audio.Title}"
            : $"已取消收藏音频素材: {audio.Title}");
    }

    private bool CanUpdateFilteredMaterialFavorites() =>
        FilteredVideoMaterials.Count > 0 || FilteredAudioMaterials.Count > 0;

    private bool CanAppendSemanticTagsToFilteredMaterials() =>
        FilteredVideoMaterials.Count > 0 && SplitSemanticTags(BatchMaterialSemanticTagsText).Count > 0;

    private bool CanClearSemanticTagsFromFilteredMaterials() => FilteredVideoMaterials.Count > 0;

    partial void OnBatchMaterialSemanticTagsTextChanged(string value)
    {
        AppendSemanticTagsToFilteredMaterialsCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanUpdateFilteredMaterialFavorites))]
    private void FavoriteFilteredMaterials()
    {
        SetFilteredMaterialFavoriteState(true);
    }

    [RelayCommand(CanExecute = nameof(CanUpdateFilteredMaterialFavorites))]
    private void UnfavoriteFilteredMaterials()
    {
        SetFilteredMaterialFavoriteState(false);
    }

    private void SetFilteredMaterialFavoriteState(bool isFavorite)
    {
        var videos = FilteredVideoMaterials.ToList();
        var audios = FilteredAudioMaterials.ToList();
        if (videos.Count == 0 && audios.Count == 0)
            return;

        var changedVideos = 0;
        foreach (var material in videos)
        {
            if (material.IsFavorite == isFavorite)
                continue;

            material.IsFavorite = isFavorite;
            UpdateFavoriteSet(_favoriteVideoMaterialKeys, material.Path, isFavorite);
            changedVideos++;
        }

        var changedAudios = 0;
        foreach (var audio in audios)
        {
            if (audio.IsFavorite == isFavorite)
                continue;

            audio.IsFavorite = isFavorite;
            UpdateFavoriteSet(_favoriteAudioMaterialKeys, audio.LocalPath, isFavorite);
            changedAudios++;
        }

        if (changedVideos > 0)
            SaveFavoriteSet(FavoriteVideoMaterialsSettingKey, _favoriteVideoMaterialKeys);
        if (changedAudios > 0)
            SaveFavoriteSet(FavoriteAudioMaterialsSettingKey, _favoriteAudioMaterialKeys);

        RefreshFilteredMaterials();
        var action = isFavorite ? "批量收藏" : "批量取消收藏";
        Log($"{action}当前筛选素材: 视频 {changedVideos}/{videos.Count}, 音频 {changedAudios}/{audios.Count}");
    }

    [RelayCommand(CanExecute = nameof(CanAppendSemanticTagsToFilteredMaterials))]
    private async Task AppendSemanticTagsToFilteredMaterials()
    {
        var tags = SplitSemanticTags(BatchMaterialSemanticTagsText);
        var videos = FilteredVideoMaterials.ToList();
        if (tags.Count == 0 || videos.Count == 0)
            return;

        var changed = await AppendSemanticTagsToMaterialsCoreAsync(videos, tags);
        BatchMaterialSemanticTagsText = string.Empty;
        Log($"已批量追加语义标签: {changed}/{videos.Count} 个视频素材 tags={string.Join(",", tags)}");
    }

    [RelayCommand(CanExecute = nameof(CanClearSemanticTagsFromFilteredMaterials))]
    private async Task ClearSemanticTagsFromFilteredMaterials()
    {
        var videos = FilteredVideoMaterials.ToList();
        if (videos.Count == 0)
            return;

        if (MessageBox.Show(
                $"清除当前筛选出的 {videos.Count} 个视频素材的手动语义标签？",
                "批量清除手动语义标签",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        var changed = await ClearSemanticTagsFromMaterialsCoreAsync(videos, "manual-batch-clear-filtered");
        Log($"已批量清除手动语义标签: {changed}/{videos.Count} 个视频素材");
    }

    private async Task<int> AppendSemanticTagsToMaterialsCoreAsync(IReadOnlyList<MediaInfo> materials, IReadOnlyList<string> tags)
    {
        var normalizedTags = tags
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (materials.Count == 0 || normalizedTags.Count == 0)
            return 0;

        var overrides = (await _manualOverrideStore.LoadAllAsync().ConfigureAwait(false)).ToList();
        var changed = 0;
        foreach (var material in materials)
        {
            var existing = FindManualOverrideForMaterial(material, overrides);
            var edited = CloneManualOverride(existing) ?? CreateOverrideShell(material);
            edited.SourcePath = string.IsNullOrWhiteSpace(edited.SourcePath) ? material.Path : edited.SourcePath;
            edited.PathHash = string.IsNullOrWhiteSpace(edited.PathHash)
                ? ManualOverrideSemanticTagProvider.ComputePathHash(material.Path)
                : edited.PathHash;
            edited.SourceId = string.IsNullOrWhiteSpace(edited.SourceId) ? $"path-{edited.PathHash}" : edited.SourceId;
            if (string.IsNullOrWhiteSpace(edited.PrimaryCategory) && material.PrimaryCategory != "-")
                edited.PrimaryCategory = material.PrimaryCategory;
            edited.Tags = edited.Tags
                .Concat(normalizedTags)
                .Where(tag => !string.IsNullOrWhiteSpace(tag))
                .Select(tag => tag.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            await _manualOverrideStore.SaveAsync(edited).ConfigureAwait(false);
            changed++;
        }

        await RebuildScoredPoolForCurrentMaterialsAsync().ConfigureAwait(false);
        var latestOverrides = await _manualOverrideStore.LoadAllAsync().ConfigureAwait(false);
        WriteManualSemanticOverrideSnapshot(latestOverrides, "manual-batch-append-filtered");
        WriteDiagnostic(
            DiagnosticLogLevel.Information,
            "semantic.manual_override.batch_saved",
            "批量手动语义标签已保存",
            "semantic",
            DiagnosticContext.Create(),
            new Dictionary<string, object?>
            {
                ["material_count"] = materials.Count,
                ["changed_count"] = changed,
                ["tags"] = normalizedTags.ToArray()
            });
        return changed;
    }

    private async Task<int> ClearSemanticTagsFromMaterialsCoreAsync(IReadOnlyList<MediaInfo> materials, string reason)
    {
        if (materials.Count == 0)
            return 0;

        var changed = 0;
        foreach (var material in materials)
        {
            await _manualOverrideStore.ClearAsync(CreateOverrideShell(material)).ConfigureAwait(false);
            changed++;
        }

        await RebuildScoredPoolForCurrentMaterialsAsync().ConfigureAwait(false);
        var latestOverrides = await _manualOverrideStore.LoadAllAsync().ConfigureAwait(false);
        WriteManualSemanticOverrideSnapshot(latestOverrides, reason);
        WriteDiagnostic(
            DiagnosticLogLevel.Information,
            "semantic.manual_override.batch_cleared",
            "批量手动语义标签已清除",
            "semantic",
            DiagnosticContext.Create(),
            new Dictionary<string, object?>
            {
                ["material_count"] = materials.Count,
                ["changed_count"] = changed,
                ["reason"] = reason
            });
        return changed;
    }

    private void LoadMaterialFavoriteState()
    {
        LoadFavoriteSet(FavoriteVideoMaterialsSettingKey, _favoriteVideoMaterialKeys);
        LoadFavoriteSet(FavoriteAudioMaterialsSettingKey, _favoriteAudioMaterialKeys);
        ApplyMaterialFavoriteState();
        RefreshFilteredMaterials();
    }

    private void ApplyMaterialFavoriteState()
    {
        foreach (var item in VideoMaterials)
            item.IsFavorite = _favoriteVideoMaterialKeys.Contains(BuildMaterialFavoriteKey(item.Path));

        foreach (var item in AudioMaterials)
            item.IsFavorite = _favoriteAudioMaterialKeys.Contains(BuildMaterialFavoriteKey(item.LocalPath));
    }

    private void LoadFavoriteSet(string settingKey, HashSet<string> target)
    {
        target.Clear();
        var raw = _userSettings.Get(settingKey);
        if (string.IsNullOrWhiteSpace(raw))
            return;

        try
        {
            foreach (var path in JsonSerializer.Deserialize<List<string>>(raw) ?? new List<string>())
            {
                var key = BuildMaterialFavoriteKey(path);
                if (!string.IsNullOrWhiteSpace(key))
                    target.Add(key);
            }
        }
        catch (Exception ex)
        {
            Log($"收藏素材索引读取失败: {ex.Message}");
        }
    }

    private void SaveFavoriteSet(string settingKey, HashSet<string> values)
    {
        var json = JsonSerializer.Serialize(values.OrderBy(value => value, StringComparer.OrdinalIgnoreCase));
        _userSettings.Set(settingKey, json);
        Log($"收藏素材索引已更新: {settingKey}={values.Count}");
    }

    private static void UpdateFavoriteSet(HashSet<string> values, string path, bool isFavorite)
    {
        var key = BuildMaterialFavoriteKey(path);
        if (string.IsNullOrWhiteSpace(key))
            return;

        if (isFavorite)
            values.Add(key);
        else
            values.Remove(key);
    }

    private static string BuildMaterialFavoriteKey(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        try
        {
            return Path.GetFullPath(path.Trim())
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return path.Trim();
        }
    }

    private static bool MatchesVideoMaterial(MediaInfo item, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;

        return ContainsSearchText(item.FileName, query)
               || ContainsSearchText(item.Path, query)
               || ContainsSearchText(item.PrimaryCategory, query)
               || ContainsSearchText(item.SemanticTagsPreview, query)
               || ContainsSearchText(item.AnalysisStatusText, query)
               || ContainsSearchText(item.VideoCodec, query)
               || ContainsSearchText(item.AudioCodec, query);
    }

    private static bool MatchesAudioMaterial(AudioAsset item, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;

        return ContainsSearchText(item.Title, query)
               || ContainsSearchText(item.LocalPath, query)
               || ContainsSearchText(item.Format, query)
               || ContainsSearchText(item.Source, query)
               || ContainsSearchText(item.LicenseName, query)
               || item.Tags.Any(tag => ContainsSearchText(tag, query));
    }

    private static bool ContainsSearchText(string? value, string query)
    {
        return !string.IsNullOrWhiteSpace(value)
               && value.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildReadableMaterialAnalysisDetails(
        MediaInfo media,
        VideoAnalysisResult? analysis,
        SourceReference? source)
    {
        var semantic = media.SemanticSummary;
        var fileNameLabel = "\u6587\u4ef6\u540d";
        var analysisStatusLabel = "\u5206\u6790\u72b6\u6001";
        var analysisCacheLabel = "\u5206\u6790\u7f13\u5b58";
        var speechSegmentCount = analysis?.SpeechSegments.Count ?? semantic?.SpeechSegments.Count ?? 0;
        return string.Join(Environment.NewLine, new[]
        {
            $"{fileNameLabel}: {media.FileName}",
            $"QuickHash: {source?.QuickHash ?? "-"}",
            $"{analysisStatusLabel}: {media.AnalysisStatusText}",
            $"AnalysisCacheStatus: {ResolveAnalysisCacheStatus(analysis)}",
            $"PrimaryCategory: {media.PrimaryCategory}",
            $"CategorySource: {media.CategorySourceText}",
            $"CategoryConfidence: {media.CategoryConfidenceText}",
            $"Tags: {media.SemanticTagsPreview}",
            $"Objects: {FormatList(semantic?.Objects)}",
            $"TextTags: {FormatList(semantic?.TextTags)}",
            $"ClusterId: {media.ClusterText}",
            $"ClusterDistance: {semantic?.ClusterDistance.ToString("F3", CultureInfo.InvariantCulture) ?? "-"}",
            $"KeyFrameCount: {analysis?.Frames.Count ?? 0}",
            $"pHash: {ResolveRepresentativeHash(analysis)}",
            $"HasSpeech: {media.HasSpeechText}",
            $"SpeechSegments: {speechSegmentCount}",
            $"SpeechOverlapSeconds: {semantic?.SpeechOverlapSeconds.ToString("F2", CultureInfo.InvariantCulture) ?? "0"}",
            $"HasProduct: {media.HasProductText}",
            $"HasTextOverlay: {media.HasTextOverlayText}",
            $"{analysisCacheLabel}: {(string.IsNullOrWhiteSpace(analysis?.CacheKey) ? "-" : analysis.CacheKey)}",
            $"RecommendedBgmMood: {InferRecommendedBgmMood(media.PrimaryCategory)}",
            $"RecommendedBgmEnergy: {InferRecommendedBgmEnergy(media.PrimaryCategory)}",
            $"RecommendedBgmBpmRange: {InferRecommendedBgmBpmRange(media.PrimaryCategory)}"
        });
    }

    [RelayCommand]
    private void AddVideoFiles()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择视频文件",
            Filter = "视频文件|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v|所有文件|*.*",
            Multiselect = true,
            InitialDirectory = _lastVideoDir
        };
        if (dlg.ShowDialog() != true)
            return;

        _lastVideoDir = Path.GetDirectoryName(dlg.FileNames[0]) ?? _lastVideoDir;
        SavePath("LastVideoDir", _lastVideoDir);
        _ = ImportVideoFilesAsync(dlg.FileNames.Distinct());
    }

    [RelayCommand]
    private void AddVideoFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择视频文件夹",
            Multiselect = false,
            InitialDirectory = _lastVideoDir
        };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.FolderName))
            return;

        _lastVideoDir = dlg.FolderName;
        SavePath("LastVideoDir", dlg.FolderName);
        var files = Directory.EnumerateFiles(dlg.FolderName, "*.*", SearchOption.TopDirectoryOnly)
            .Distinct();
        _ = ImportVideoFilesAsync(files);
    }

    [RelayCommand]
    private void AddAudioFiles()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择音频文件",
            Filter = "音频文件|*.mp3;*.wav;*.aac;*.m4a;*.flac;*.ogg|所有文件|*.*",
            Multiselect = true,
            InitialDirectory = _lastAudioDir
        };
        if (dlg.ShowDialog() != true)
            return;

        _lastAudioDir = Path.GetDirectoryName(dlg.FileNames[0]) ?? _lastAudioDir;
        SavePath("LastAudioDir", _lastAudioDir);
        _ = ImportAudioFilesAsync(dlg.FileNames.Distinct());
    }

    [RelayCommand]
    private void AddAudioFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择音频文件夹",
            Multiselect = false,
            InitialDirectory = _lastAudioDir
        };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.FolderName))
            return;

        _lastAudioDir = dlg.FolderName;
        SavePath("LastAudioDir", dlg.FolderName);
        var files = Directory.EnumerateFiles(dlg.FolderName, "*.*", SearchOption.TopDirectoryOnly)
            .Distinct();
        _ = ImportAudioFilesAsync(files);
    }

    public void ImportAudioFromDrop(string[] files)
    {
        _ = ImportAudioFilesAsync(files.Distinct());
    }

    public void ImportMaterialsFromPaths(IEnumerable<string> files)
    {
        var materialPaths = files
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (materialPaths.Length == 0)
            return;

        var videoPaths = materialPaths
            .Where(path => VideoExtensions.Contains(Path.GetExtension(path)))
            .ToArray();
        var audioPaths = materialPaths
            .Where(path => AudioExtensions.Contains(Path.GetExtension(path)))
            .ToArray();

        if (videoPaths.Length > 0)
            _ = ImportVideoFilesAsync(videoPaths);
        if (audioPaths.Length > 0)
            _ = ImportAudioFilesAsync(audioPaths);
    }

    [RelayCommand]
    private void ClearAudio()
    {
        AudioMaterials.Clear();
        HasAudioMaterials = false;
    }

    [RelayCommand]
    private void ClearInvalidAudio()
    {
        var invalidItems = AudioMaterials
            .Where(a => string.IsNullOrWhiteSpace(a.LocalPath) || !File.Exists(a.LocalPath))
            .ToList();

        foreach (var item in invalidItems)
            AudioMaterials.Remove(item);

        HasAudioMaterials = AudioMaterials.Count > 0;
        Log($"已清理无效音频 {invalidItems.Count} 首，剩余 {AudioMaterials.Count} 首");
    }

    private async Task ImportAudioFilesAsync(IEnumerable<string> paths)
    {
        var newItems = new List<AudioAsset>();
        foreach (var path in paths)
        {
            if (!TryValidateMaterialImportCandidate("音频", path, AudioExtensions, out var fileSize))
                continue;

            if (AudioMaterials.Any(m => string.Equals(m.LocalPath, path, StringComparison.OrdinalIgnoreCase)))
            {
                AddMaterialImportFeedback(
                    "音频",
                    path,
                    "已在素材库中，跳过重复导入",
                    "如需重新导入，请先从音频素材列表中移除旧条目。");
                continue;
            }

            newItems.Add(new AudioAsset
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                Title = Path.GetFileNameWithoutExtension(path),
                LocalPath = path,
                Format = Path.GetExtension(path).TrimStart('.'),
                FileSizeBytes = fileSize,
                ImportedAt = DateTime.UtcNow
            });
        }

        if (newItems.Count == 0)
            return;

        PostToUi(() =>
        {
            foreach (var item in newItems)
                AudioMaterials.Add(item);

            HasAudioMaterials = AudioMaterials.Count > 0;
            if (newItems.Count > 0)
                SelectedAudioMaterial = newItems[0];
        });

        AddMaterialImportFeedback(
            "音频",
            newItems.Count == 1 ? newItems[0].LocalPath : $"{newItems.Count} 个文件",
            newItems.Count == 1 ? "已导入音频素材" : $"已导入 {newItems.Count} 个音频素材",
            "可在“音频素材”页签试听，或点击“管理”查看来源、许可证和文件状态。",
            "#3BD17F");

        foreach (var item in newItems)
            _ = GenerateWaveformAsync(item);

        if (!IsFfprobeReady)
            return;

        foreach (var item in newItems)
            await ProbeAudioAsync(item).ConfigureAwait(false);
    }

    private async Task ProbeAudioAsync(AudioAsset item)
    {
        try
        {
            var result = await _probeClient.ProbeAsync(item.LocalPath).ConfigureAwait(false);
            if (result == null)
            {
                AddMaterialImportFeedback(
                    "音频",
                    item.LocalPath,
                    "无法读取音频媒体信息",
                    "文件已保留在素材库中；如无法试听或渲染，请换用可被 FFprobe 识别的音频文件。");
                return;
            }

            PostToUi(() =>
            {
                var existing = AudioMaterials.FirstOrDefault(m =>
                    string.Equals(m.LocalPath, item.LocalPath, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                    return;

                existing.Duration = result.Duration;
                existing.Format = result.AudioCodec ?? Path.GetExtension(item.LocalPath).TrimStart('.');
                RefreshFilteredMaterials();

                if (ShouldRefreshPreviewTrackForMedia(item.LocalPath))
                    RefreshTimelinePresentation();
            });
        }
        catch (Exception ex)
        {
            AddMaterialImportFeedback(
                "音频",
                item.LocalPath,
                "音频探针失败",
                "文件已保留在素材库中；请确认文件未损坏、未被占用，或换用常见编码格式。",
                "#F06060");
            Log($"音频探针失败 {item.LocalPath}: {ex.GetType().Name} - {ex.Message}");
            // Keep the imported shell item when probing fails.
        }
    }

    private async Task GenerateWaveformAsync(AudioAsset item)
    {
        try
        {
            var path = await RunLimitedMaterialAssetOperationAsync(ct =>
                    new Mixcut.FFmpeg.FfmpegExecutor(_ffEnv)
                        .GenerateWaveformAsync(
                            item.LocalPath,
                            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "waveforms"),
                            ct))
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(path))
                return;

            PostToUi(() =>
            {
                var match = AudioMaterials.FirstOrDefault(m =>
                    string.Equals(m.LocalPath, item.LocalPath, StringComparison.OrdinalIgnoreCase));
                if (match == null)
                    return;

                match.WaveformPath = path;
                RefreshFilteredMaterials();

                if (ShouldRefreshPreviewTrackForMedia(item.LocalPath))
                    RefreshTimelinePresentation();
            });
        }
        catch (Exception ex)
        {
            Log($"音频波形生成失败 {item.LocalPath}: {ex.Message}");
        }
    }

    [RelayCommand]
    private void ClearVideos()
    {
        VideoMaterials.Clear();
        HasVideoMaterials = false;
        RefreshCapacityEstimate();
    }

    public void ImportFromDrop(string[] files)
    {
        ImportMaterialsFromPaths(files);
    }

    private async Task ImportVideoFilesAsync(IEnumerable<string> paths)
    {
        var newItems = new List<MediaInfo>();
        foreach (var path in paths)
        {
            if (!TryValidateMaterialImportCandidate("视频", path, VideoExtensions, out var fileSize))
                continue;

            if (VideoMaterials.Any(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                AddMaterialImportFeedback(
                    "视频",
                    path,
                    "已在素材库中，跳过重复导入",
                    "如需重新导入，请先从视频素材列表中移除旧条目。");
                continue;
            }

            newItems.Add(new MediaInfo
            {
                Id = Path.GetFileNameWithoutExtension(path),
                Path = path,
                FileName = Path.GetFileName(path),
                FileSize = fileSize,
                ImportedAt = DateTime.UtcNow
            });
        }

        if (newItems.Count == 0)
            return;

        PostToUi(() =>
        {
            foreach (var item in newItems)
                VideoMaterials.Add(item);

            HasVideoMaterials = VideoMaterials.Count > 0;
            RefreshCapacityEstimate();
            if (newItems.Count > 0)
                SelectedVideoMaterial = newItems[0];
        });

        if (!IsFfprobeReady)
            return;

        foreach (var item in newItems)
            await ProbeAndUpdateAsync(item).ConfigureAwait(false);
    }

    private async Task ProbeAndUpdateAsync(MediaInfo item)
    {
        try
        {
            var result = await _probeClient.ProbeAsync(item.Path).ConfigureAwait(false);
            if (result == null)
            {
                AddMaterialImportFeedback(
                    "视频",
                    item.Path,
                    "无法读取视频媒体信息",
                    "文件已保留在素材库中；如无法预览或渲染，请换用可被 FFprobe 识别的视频文件。");
                return;
            }

            PostToUi(() =>
            {
                var existing = VideoMaterials.FirstOrDefault(m =>
                    string.Equals(m.Path, item.Path, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                    return;
                var idx = VideoMaterials.IndexOf(existing);
                if (idx < 0)
                    return;

                existing.Duration = result.Duration;
                existing.Width = result.Width;
                existing.Height = result.Height;
                existing.Fps = result.Fps;
                existing.VideoCodec = result.VideoCodec;
                existing.AudioCodec = result.AudioCodec;
                existing.Bitrate = result.Bitrate;
                existing.HasAudio = result.HasAudio;

                VideoMaterials.RemoveAt(idx);
                VideoMaterials.Insert(idx, existing);
                _ = GenerateThumbnailAsync(existing);
                if (existing.HasAudio)
                    _ = GenerateVideoWaveformAsync(existing);

                Log($"探针成功: {item.FileName} {result.Width}x{result.Height} {result.Fps}fps {result.Duration:F1}s");
                RefreshCapacityEstimate();

                if (ShouldRefreshPreviewTrackForMedia(item.Path))
                    RefreshTimelinePresentation();
            });
        }
        catch (Exception ex)
        {
            AddMaterialImportFeedback(
                "视频",
                item.Path,
                "视频探针失败",
                "文件已保留在素材库中；请确认文件未损坏、未被占用，或换用常见编码格式。",
                "#F06060");
            Log($"探针失败 {item.FileName}: {ex.GetType().Name} - {ex.Message}");
        }
    }

    private bool TryValidateMaterialImportCandidate(
        string kindText,
        string path,
        ISet<string> supportedExtensions,
        out long fileSize)
    {
        fileSize = 0;
        if (string.IsNullOrWhiteSpace(path))
        {
            AddMaterialImportFeedback(kindText, path, "路径为空，无法导入", "请重新选择有效文件。", "#F06060");
            return false;
        }

        string extension;
        try
        {
            extension = Path.GetExtension(path);
        }
        catch (Exception ex)
        {
            AddMaterialImportFeedback(kindText, path, "文件路径格式无法识别", $"请检查路径后重试：{ex.Message}", "#F06060");
            return false;
        }

        if (!supportedExtensions.Contains(extension))
        {
            var supported = string.Join(", ", supportedExtensions.OrderBy(item => item, StringComparer.OrdinalIgnoreCase));
            AddMaterialImportFeedback(kindText, path, $"不支持 {extension} 格式", $"请选择支持的格式：{supported}");
            return false;
        }

        try
        {
            if (!File.Exists(path))
            {
                AddMaterialImportFeedback(kindText, path, "文件不存在或已被移动", "请重新选择文件，或检查外接磁盘/网络目录是否可用。", "#F06060");
                return false;
            }

            fileSize = new FileInfo(path).Length;
            return true;
        }
        catch (Exception ex)
        {
            AddMaterialImportFeedback(kindText, path, "无法读取文件信息", $"请确认文件权限和占用状态后重试：{ex.Message}", "#F06060");
            return false;
        }
    }

    private async Task GenerateThumbnailAsync(MediaInfo item)
    {
        try
        {
            var path = await RunLimitedMaterialAssetOperationAsync(_ =>
                    new Mixcut.FFmpeg.FfmpegExecutor(_ffEnv)
                        .ExtractThumbnailAsync(
                            item.Path,
                            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "thumbnails")))
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(path))
                return;

            PostToUi(() =>
            {
                var match = VideoMaterials.FirstOrDefault(m =>
                    string.Equals(m.Path, item.Path, StringComparison.OrdinalIgnoreCase));
                var idx = match == null ? -1 : VideoMaterials.IndexOf(match);
                if (idx < 0)
                    return;

                match!.ThumbnailPath = path;
                VideoMaterials.RemoveAt(idx);
                VideoMaterials.Insert(idx, match);

                if (ShouldRefreshPreviewTrackForMedia(item.Path))
                    RefreshTimelinePresentation();
            });
        }
        catch (Exception ex)
        {
            Log($"缩略图生成失败 {item.Path}: {ex.Message}");
        }
    }

    private async Task GenerateVideoWaveformAsync(MediaInfo item)
    {
        try
        {
            var path = await RunLimitedMaterialAssetOperationAsync(ct =>
                    new Mixcut.FFmpeg.FfmpegExecutor(_ffEnv)
                        .GenerateWaveformAsync(
                            item.Path,
                            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "waveforms"),
                            ct))
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(path))
                return;

            PostToUi(() =>
            {
                var match = VideoMaterials.FirstOrDefault(m =>
                    string.Equals(m.Path, item.Path, StringComparison.OrdinalIgnoreCase));
                var idx = match == null ? -1 : VideoMaterials.IndexOf(match);
                if (idx < 0)
                    return;

                match!.WaveformPath = path;
                VideoMaterials.RemoveAt(idx);
                VideoMaterials.Insert(idx, match);

                if (ShouldRefreshPreviewTrackForMedia(item.Path))
                    RefreshTimelinePresentation();
            });
        }
        catch (Exception ex)
        {
            Log($"视频波形生成失败 {item.Path}: {ex.Message}");
        }
    }

    private bool ShouldRefreshPreviewTrackForMedia(string mediaPath)
    {
        return HasPreviewMedia &&
               !string.IsNullOrWhiteSpace(_currentMediaPath) &&
               string.Equals(_currentMediaPath, mediaPath, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<string?> RunLimitedMaterialAssetOperationAsync(Func<CancellationToken, Task<string?>> operation)
    {
        await _materialAssetGenerationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await operation(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _materialAssetGenerationGate.Release();
        }
    }

    private void RefreshMaterialSemanticSummaries(IReadOnlyList<ManualSemanticOverride>? manualOverrides = null)
    {
        for (var i = 0; i < VideoMaterials.Count; i++)
        {
            var material = VideoMaterials[i];
            var analysis = _analysisResults.FirstOrDefault(result =>
                string.Equals(result.VideoPath, material.Path, StringComparison.OrdinalIgnoreCase));
            ApplySemanticSummary(material, analysis, manualOverrides);
            VideoMaterials.RemoveAt(i);
            VideoMaterials.Insert(i, material);
        }
    }

    private static void ApplySemanticSummary(
        MediaInfo material,
        VideoAnalysisResult? analysis,
        IReadOnlyList<ManualSemanticOverride>? manualOverrides = null)
    {
        var manualOverride = FindManualOverrideForMaterial(material, manualOverrides);
        if (analysis == null)
        {
            if (manualOverride != null)
            {
                ApplyManualOverrideSummary(material, manualOverride, "未分析");
                return;
            }

            material.AnalysisStatusText = "未分析";
            material.PrimaryCategory = "-";
            material.SemanticTagsPreview = "-";
            material.CategorySource = "-";
            material.CategoryConfidence = 0;
            material.ClusterId = -1;
            material.HasSpeech = false;
            material.HasProduct = false;
            material.HasTextOverlay = false;
            material.SemanticSummary = null;
            return;
        }

        var semantics = analysis.SegmentSemantics
            .Select(item => item.SemanticInfo)
            .Where(item => item != null)
            .ToList();
        material.AnalysisStatusText = analysis.Status.ToString();
        if (semantics.Count == 0)
        {
            if (manualOverride != null)
            {
                ApplyManualOverrideSummary(material, manualOverride, analysis.Status.ToString());
                return;
            }

            material.PrimaryCategory = "-";
            material.SemanticTagsPreview = "-";
            material.CategorySource = "-";
            material.CategoryConfidence = 0;
            material.ClusterId = -1;
            material.HasSpeech = analysis.SpeechSegments.Count > 0;
            material.HasProduct = false;
            material.HasTextOverlay = false;
            material.SemanticSummary = null;
            return;
        }

        var manual = semantics.FirstOrDefault(item => item.IsManualOverride);
        var topCategory = semantics
            .GroupBy(item => item.PrimaryCategory, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count())
            .First();
        var representative = manual ?? semantics
            .OrderByDescending(item => item.CategoryConfidence)
            .First();
        var tags = manual != null
            ? (manual.EffectiveTags.Count > 0 ? manual.EffectiveTags : manual.Tags)
                .Where(tag => !string.IsNullOrWhiteSpace(tag))
                .Select(tag => tag.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .ToList()
            : semantics
                .SelectMany(item => item.Tags)
                .Where(tag => !string.IsNullOrWhiteSpace(tag))
                .GroupBy(tag => tag, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .Select(group => group.Key)
                .ToList();
        var cluster = semantics
            .Where(item => item.ClusterId >= 0)
            .GroupBy(item => item.ClusterId)
            .OrderByDescending(group => group.Count())
            .Select(group => group.Key)
            .FirstOrDefault(-1);

        material.PrimaryCategory = string.IsNullOrWhiteSpace(representative.PrimaryCategory)
            ? string.IsNullOrWhiteSpace(topCategory.Key) ? "Unknown" : topCategory.Key
            : representative.PrimaryCategory;
        material.SemanticTagsPreview = tags.Count == 0 ? "-" : string.Join(", ", tags);
        material.CategorySource = representative.CategorySource;
        material.CategoryConfidence = representative.CategoryConfidence;
        material.ClusterId = cluster;
        material.HasSpeech = semantics.Any(item => item.HasSpeech);
        material.HasProduct = semantics.Any(item => item.HasProduct);
        material.HasTextOverlay = semantics.Any(item => item.HasTextOverlay);
        material.SemanticSummary = representative.Clone();
    }

    private static ManualSemanticOverride? FindManualOverrideForMaterial(
        MediaInfo material,
        IReadOnlyList<ManualSemanticOverride>? manualOverrides)
    {
        if (manualOverrides == null || manualOverrides.Count == 0)
            return null;

        var pathHash = ManualOverrideSemanticTagProvider.ComputePathHash(material.Path);
        return manualOverrides.FirstOrDefault(item =>
            (!string.IsNullOrWhiteSpace(item.SourcePath) &&
             string.Equals(item.SourcePath, material.Path, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(item.PathHash) &&
                string.Equals(item.PathHash, pathHash, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(item.SourceId) &&
                (string.Equals(item.SourceId, pathHash, StringComparison.OrdinalIgnoreCase)
                 || string.Equals(item.SourceId, $"path-{pathHash}", StringComparison.OrdinalIgnoreCase))));
    }

    private static ManualSemanticOverride? CloneManualOverride(ManualSemanticOverride? item)
    {
        if (item == null)
            return null;

        return new ManualSemanticOverride
        {
            SourceId = item.SourceId,
            SegmentId = item.SegmentId,
            QuickHash = item.QuickHash,
            PathHash = item.PathHash,
            SourcePath = item.SourcePath,
            PrimaryCategory = item.PrimaryCategory,
            CategoryConfidence = item.CategoryConfidence,
            Tags = item.Tags.ToList(),
            Objects = item.Objects.ToList(),
            TextTags = item.TextTags.ToList(),
            HasSpeech = item.HasSpeech,
            HasProduct = item.HasProduct,
            HasTextOverlay = item.HasTextOverlay,
            Notes = item.Notes,
            UpdatedAt = item.UpdatedAt,
            Version = item.Version
        };
    }

    private static void ApplyManualOverrideSummary(
        MediaInfo material,
        ManualSemanticOverride manualOverride,
        string analysisStatus)
    {
        var manualTags = manualOverride.Tags
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();
        material.AnalysisStatusText = analysisStatus;
        material.PrimaryCategory = string.IsNullOrWhiteSpace(manualOverride.PrimaryCategory)
            ? "-"
            : manualOverride.PrimaryCategory.Trim();
        material.SemanticTagsPreview = manualTags.Count == 0 ? "-" : string.Join(", ", manualTags);
        material.CategorySource = "ManualOverride";
        material.CategoryConfidence = manualOverride.CategoryConfidence;
        material.ClusterId = -1;
        material.HasSpeech = manualOverride.HasSpeech == true;
        material.HasProduct = manualOverride.HasProduct == true;
        material.HasTextOverlay = manualOverride.HasTextOverlay == true;
        material.SemanticSummary = new SegmentSemanticInfo
        {
            PrimaryCategory = string.IsNullOrWhiteSpace(manualOverride.PrimaryCategory)
                ? "Unknown"
                : manualOverride.PrimaryCategory.Trim(),
            CategorySource = "ManualOverride",
            CategoryConfidence = manualOverride.CategoryConfidence,
            Tags = manualOverride.Tags.ToList(),
            ManualTags = manualOverride.Tags.ToList(),
            EffectiveTags = manualOverride.Tags.ToList(),
            Objects = manualOverride.Objects.ToList(),
            TextTags = manualOverride.TextTags.ToList(),
            IsManualOverride = true,
            HasSpeech = manualOverride.HasSpeech == true,
            HasProduct = manualOverride.HasProduct == true,
            HasTextOverlay = manualOverride.HasTextOverlay == true,
            ManualNotes = manualOverride.Notes,
            ClusterId = -1
        };
    }

    [RelayCommand]
    private async Task ShowMaterialAnalysisDetails(MediaInfo? media)
    {
        media = ResolveActiveVideoMaterial(media);
        if (media == null)
        {
            var message = VideoMaterials.Count == 0
                ? "请先导入并分析至少一个视频素材，再查看分析详情。"
                : "请先在素材列表中选中一个视频，再查看分析详情。";
            CapacityStatusText = message;
            MessageBox.Show(message, "分析详情", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var analysis = _analysisResults.FirstOrDefault(result =>
            string.Equals(result.VideoPath, media.Path, StringComparison.OrdinalIgnoreCase));
        var hasLocalFile = !string.IsNullOrWhiteSpace(media.Path) && File.Exists(media.Path);
        if (!hasLocalFile && analysis == null && media.SemanticSummary == null)
        {
            var message = string.IsNullOrWhiteSpace(media.Path)
                ? "当前素材没有有效文件路径，无法显示分析详情。请重新导入素材后再分析。"
                : $"当前素材文件不存在，且没有可展示的分析结果：\n{media.Path}\n\n请重新导入素材后先执行“分析选中”或“分析全部”。";
            CapacityStatusText = "当前素材缺少可展示的分析资源，请重新导入后再分析。";
            MessageBox.Show(message, "分析详情", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!HasUsableMaterialAnalysisDetails(media, analysis))
        {
            var message = $"当前素材还没有可展示的分析详情。\n\n素材状态：{media.AnalysisStatusText}\n\n请先执行“分析选中”或“分析全部”，生成结果后再查看。";
            CapacityStatusText = "当前素材尚未产出分析详情，请先执行分析。";
            MessageBox.Show(message, "分析详情", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var source = hasLocalFile
            ? PathPrivacySanitizer.CreateSourceReference(media.Path)
            : null;
        var readableDetails = BuildReadableMaterialAnalysisDetails(media, analysis, source);
        var result = MessageBox.Show(
            BuildMaterialAnalysisDetailsPrompt(readableDetails, hasLocalFile),
            "素材分析详情",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);
        if (result == MessageBoxResult.Yes)
            await EditMaterialSemanticTags(media);
    }

    private static bool HasUsableMaterialAnalysisDetails(MediaInfo media, VideoAnalysisResult? analysis)
    {
        if (media.SemanticSummary != null)
            return true;

        return analysis is { Status: not AnalysisStatus.NotAnalyzed };
    }

    private static string BuildMaterialAnalysisDetailsPrompt(string details, bool hasLocalFile)
    {
        return string.Join(
            Environment.NewLine,
            hasLocalFile ? "素材文件存在，本次显示的是当前可用分析详情。" : "素材原文件当前不可访问，本次显示的是已缓存/已写入的分析详情。",
            string.Empty,
            details,
            string.Empty,
            "是否继续编辑该素材的语义标签？");
    }

    [RelayCommand]
    private async Task EditMaterialSemanticTags(MediaInfo? media)
    {
        media ??= SelectedVideoMaterial;
        if (media == null)
            return;

        var dialogResult = ShowSemanticEditDialog(media);
        if (dialogResult == null)
            return;

        if (dialogResult.ClearRequested)
        {
            await ClearMaterialSemanticTagsCoreAsync(media, "manual-clear-from-edit-dialog").ConfigureAwait(false);
            return;
        }

        var edited = dialogResult.Override;
        if (edited == null)
            return;

        await _manualOverrideStore.SaveAsync(edited).ConfigureAwait(false);
        await RebuildScoredPoolForCurrentMaterialsAsync().ConfigureAwait(false);
        WriteManualSemanticOverrideSnapshot(
            await _manualOverrideStore.LoadAllAsync().ConfigureAwait(false),
            "manual-save");
        WriteDiagnostic(
            DiagnosticLogLevel.Information,
            "semantic.manual_override.saved",
            "手动语义标签已保存",
            "semantic",
            DiagnosticContext.Create().WithSource(media.Path),
            new Dictionary<string, object?>
            {
                ["primary_category"] = edited.PrimaryCategory,
                ["tags"] = edited.Tags.ToArray(),
                ["has_speech"] = edited.HasSpeech,
                ["has_product"] = edited.HasProduct,
                ["has_text_overlay"] = edited.HasTextOverlay
            });
    }

    [RelayCommand]
    private async Task ClearMaterialSemanticTags(MediaInfo? media)
    {
        media ??= SelectedVideoMaterial;
        if (media == null)
            return;

        if (MessageBox.Show($"清除 {media.FileName} 的手动语义标签？", "清除手动标签", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        await ClearMaterialSemanticTagsCoreAsync(media, "manual-clear").ConfigureAwait(false);
    }

    private async Task ClearMaterialSemanticTagsCoreAsync(MediaInfo media, string reason)
    {
        await _manualOverrideStore.ClearAsync(CreateOverrideShell(media)).ConfigureAwait(false);
        await RebuildScoredPoolForCurrentMaterialsAsync().ConfigureAwait(false);
        WriteManualSemanticOverrideSnapshot(
            await _manualOverrideStore.LoadAllAsync().ConfigureAwait(false),
            reason);
        WriteDiagnostic(
            DiagnosticLogLevel.Information,
            "semantic.manual_override.cleared",
            "手动语义标签已清除",
            "semantic",
            DiagnosticContext.Create().WithSource(media.Path),
            new Dictionary<string, object?>
            {
                ["reason"] = reason
            });
    }

    private SemanticEditDialogResult? ShowSemanticEditDialog(MediaInfo media)
    {
        var semantic = media.SemanticSummary;
        var categoryBox = new TextBox { Text = media.PrimaryCategory == "-" ? string.Empty : media.PrimaryCategory, MinWidth = 280 };
        var tagsBox = new TextBox { Text = media.SemanticTagsPreview == "-" ? string.Empty : media.SemanticTagsPreview, MinWidth = 280 };
        var hasSpeechBox = new CheckBox { Content = "HasSpeech", IsChecked = media.HasSpeech };
        var hasProductBox = new CheckBox { Content = "HasProduct", IsChecked = media.HasProduct };
        var hasTextBox = new CheckBox { Content = "HasTextOverlay", IsChecked = media.HasTextOverlay };
        var notesBox = new TextBox { Text = semantic?.ManualNotes ?? string.Empty, MinWidth = 280, MinHeight = 54, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        var ok = false;
        var clear = false;

        var panel = new StackPanel { Margin = new Thickness(14) };
        AddLabeledControl(panel, "PrimaryCategory", categoryBox);
        AddLabeledControl(panel, "Tags（逗号分隔）", tagsBox);
        panel.Children.Add(hasSpeechBox);
        panel.Children.Add(hasProductBox);
        panel.Children.Add(hasTextBox);
        AddLabeledControl(panel, "Notes", notesBox);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var save = new Button { Content = "保存", Width = 72, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var clearButton = new Button { Content = "清除", Width = 72, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "取消", Width = 72, IsCancel = true };
        buttons.Children.Add(save);
        buttons.Children.Add(clearButton);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = $"编辑标签 - {media.FileName}",
            Content = panel,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Application.Current?.MainWindow
        };
        save.Click += (_, _) =>
        {
            ok = true;
            window.Close();
        };
        clearButton.Click += (_, _) =>
        {
            clear = true;
            window.Close();
        };
        window.ShowDialog();
        if (clear)
            return SemanticEditDialogResult.Clear;
        if (!ok)
            return null;

        var result = CreateOverrideShell(media);
        result.PrimaryCategory = string.IsNullOrWhiteSpace(categoryBox.Text) ? null : categoryBox.Text.Trim();
        result.Tags = SplitSemanticTags(tagsBox.Text);
        result.HasSpeech = hasSpeechBox.IsChecked == true;
        result.HasProduct = hasProductBox.IsChecked == true;
        result.HasTextOverlay = hasTextBox.IsChecked == true;
        result.Notes = string.IsNullOrWhiteSpace(notesBox.Text) ? null : notesBox.Text.Trim();
        return SemanticEditDialogResult.Save(result);
    }

    private sealed class SemanticEditDialogResult
    {
        private SemanticEditDialogResult(bool clearRequested, ManualSemanticOverride? semanticOverride)
        {
            ClearRequested = clearRequested;
            Override = semanticOverride;
        }

        public bool ClearRequested { get; }

        public ManualSemanticOverride? Override { get; }

        public static SemanticEditDialogResult Clear { get; } = new(true, null);

        public static SemanticEditDialogResult Save(ManualSemanticOverride semanticOverride) => new(false, semanticOverride);
    }

    private static void AddLabeledControl(Panel panel, string label, Control control)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 3) });
        panel.Children.Add(control);
    }

    private static ManualSemanticOverride CreateOverrideShell(MediaInfo media)
    {
        var pathHash = ManualOverrideSemanticTagProvider.ComputePathHash(media.Path);
        return new ManualSemanticOverride
        {
            SourceId = $"path-{pathHash}",
            PathHash = pathHash,
            SourcePath = media.Path
        };
    }

    private static List<string> SplitSemanticTags(string text)
    {
        return text
            .Split(new[] { ',', '\uFF0C', ';', '\uFF1B', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(tag => tag.Trim())
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private string? WriteManualSemanticOverrideSnapshot(
        IReadOnlyList<ManualSemanticOverride> overrides,
        string reason)
    {
        try
        {
            var semanticDir = Path.Combine(_logManager.BaseDirectory, "semantic");
            Directory.CreateDirectory(semanticDir);
            var snapshot = new
            {
                schema_version = "manual-semantic-overrides-v1",
                created_at_utc = DateTime.UtcNow,
                reason,
                total_count = overrides.Count,
                overrides = overrides
                    .OrderBy(ResolveManualOverrideAuditId, StringComparer.OrdinalIgnoreCase)
                    .Take(200)
                    .Select(item => new
                    {
                        source_id = item.SourceId,
                        segment_id = item.SegmentId,
                        quick_hash = item.QuickHash,
                        path_hash = item.PathHash,
                        source_path = PathPrivacySanitizer.SanitizePath(item.SourcePath ?? string.Empty),
                        primary_category = item.PrimaryCategory,
                        category_confidence = item.CategoryConfidence,
                        tags = item.Tags.ToList(),
                        objects = item.Objects.ToList(),
                        text_tags = item.TextTags.ToList(),
                        has_speech = item.HasSpeech,
                        has_product = item.HasProduct,
                        has_text_overlay = item.HasTextOverlay,
                        notes_present = !string.IsNullOrWhiteSpace(item.Notes),
                        updated_at = item.UpdatedAt,
                        version = item.Version
                    })
                    .ToList()
            };

            var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(semanticDir, "manual-overrides-status.json"), json);
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "semantic.manual_override.snapshot",
                "Manual semantic override snapshot written for diagnostics.",
                "semantic",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["reason"] = reason,
                    ["total_count"] = overrides.Count
                });
            return json;
        }
        catch (Exception ex)
        {
            Log($"Manual semantic override snapshot failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private static string ResolveManualOverrideAuditId(ManualSemanticOverride item)
    {
        if (!string.IsNullOrWhiteSpace(item.SourceId))
            return item.SourceId;
        if (!string.IsNullOrWhiteSpace(item.QuickHash))
            return item.QuickHash;
        if (!string.IsNullOrWhiteSpace(item.PathHash))
            return item.PathHash;
        if (!string.IsNullOrWhiteSpace(item.SegmentId))
            return item.SegmentId;
        return item.SourcePath ?? string.Empty;
    }

    private static string FormatList(IReadOnlyCollection<string>? values)
    {
        return values == null || values.Count == 0 ? "-" : string.Join(", ", values);
    }

    private static string ResolveAnalysisCacheStatus(VideoAnalysisResult? analysis)
    {
        if (analysis == null)
            return "NotAnalyzed";
        if (!string.IsNullOrWhiteSpace(analysis.CacheKey))
            return "Available";
        return analysis.Status == AnalysisStatus.NotAnalyzed ? "NotAnalyzed" : "NoCacheKey";
    }

    private static string ResolveRepresentativeHash(VideoAnalysisResult? analysis)
    {
        var hash = analysis?.SegmentSemantics
            .Select(item => item.SemanticInfo)
            .FirstOrDefault()?
            .FallbackReason;
        var frameHash = analysis?.Frames.FirstOrDefault()?.PerceptualHash;
        return frameHash is > 0 ? frameHash.Value.ToString("X") : hash ?? "-";
    }

    private static string InferRecommendedBgmMood(string category) => category.ToLowerInvariant() switch
    {
        var value when value.Contains("water") || value.Contains("forest") || value.Contains("nature") || value.Contains("ocean") => "nature, calm, cinematic",
        var value when value.Contains("product") => "clean, commercial, upbeat",
        var value when value.Contains("city") || value.Contains("sport") => "energetic, electronic",
        _ => "background, upbeat"
    };

    private static string InferRecommendedBgmEnergy(string category) => category.ToLowerInvariant() switch
    {
        var value when value.Contains("sport") || value.Contains("city") => "High",
        var value when value.Contains("forest") || value.Contains("ocean") || value.Contains("water") => "Low/Medium",
        _ => "Medium"
    };

    private static string InferRecommendedBgmBpmRange(string category) => category.ToLowerInvariant() switch
    {
        var value when value.Contains("sport") || value.Contains("city") => "120-160",
        var value when value.Contains("product") => "90-130",
        var value when value.Contains("forest") || value.Contains("ocean") || value.Contains("water") => "60-100",
        _ => "70-140"
    };
}
