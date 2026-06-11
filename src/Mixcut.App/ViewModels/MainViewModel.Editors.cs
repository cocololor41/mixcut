using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Publishing;
using Mixcut.Core.Models.Quality;
using Mixcut.Core.Models.Subtitles;
using Mixcut.Core.Services;
using Mixcut.Core.Services.Rhythm;
using Mixcut.Core.Services.Subtitles;
using Mixcut.FFmpeg;
using Mixcut.FFmpeg.Quality;
using SkiaSharp;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel
{
    private const int TimelineEditHistoryLimit = 30;
    private readonly List<TimelineEditSnapshot> _timelineUndoHistory = new();
    private readonly List<TimelineEditSnapshot> _timelineRedoHistory = new();
    private bool _suppressTimelineHistoryCapture;

    [RelayCommand]
    private void OpenSubtitleEditor()
    {
        var path = ResolveCurrentSubtitleSourcePath();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Log("字幕编辑器未找到可读取的 .srt/.vtt 文件。");
            var picker = new OpenFileDialog
            {
                Title = "选择字幕文件",
                Filter = "Subtitle Files (*.srt;*.vtt)|*.srt;*.vtt|SRT Files (*.srt)|*.srt|VTT Files (*.vtt)|*.vtt|All Files (*.*)|*.*",
                Multiselect = false,
                CheckFileExists = true
            };

            if (picker.ShowDialog() == true && !string.IsNullOrWhiteSpace(picker.FileName))
            {
                path = picker.FileName;
            }
            else
            {
                SubtitleValidationText = "未找到当前任务字幕；可手动选择 .srt 或 .vtt 文件。";
                Log("字幕编辑器未找到可读取的 .srt/.vtt 文件，且用户未手动选择字幕。");
                MessageBox.Show("当前没有可打开的字幕文件。请先选择任务字幕，或手动选择 .srt/.vtt 文件。", "打开字幕", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }

        SubtitleCues = new ObservableCollection<SubtitleCue>(SubtitleDocumentService.Load(path));
        SubscribeSubtitleCueChanges();
        SelectedSubtitleCue = SubtitleCues.FirstOrDefault();
        SubtitleFilePath = path;
        EditedSubtitleFilePath = BuildEditedSubtitlePath(path);
        GeneratedSubtitleFilePath = string.Empty;
        IsSubtitleDirty = false;
        ValidateSubtitleCues();
        EnableAutoSubtitles = true;
        EnableAiGeneratedSubtitles = false;
        OnPropertyChanged(nameof(HasSubtitleCues));
        Log($"已打开字幕编辑器: {Path.GetFileName(path)}，{SubtitleCues.Count} 条。");
    }

    [RelayCommand]
    private void DeleteSubtitleCue()
    {
        if (SelectedSubtitleCue == null)
            return;

        var index = SubtitleCues.IndexOf(SelectedSubtitleCue);
        SelectedSubtitleCue.PropertyChanged -= OnSubtitleCueChanged;
        SubtitleCues.Remove(SelectedSubtitleCue);
        SelectedSubtitleCue = SubtitleCues.ElementAtOrDefault(Math.Clamp(index, 0, Math.Max(0, SubtitleCues.Count - 1)));
        OnPropertyChanged(nameof(HasSubtitleCues));
        MarkSubtitleDirty();
    }

    [RelayCommand]
    private void MergeSubtitleCue()
    {
        if (SelectedSubtitleCue == null)
            return;

        var index = SubtitleCues.IndexOf(SelectedSubtitleCue);
        if (index < 0 || index >= SubtitleCues.Count - 1)
            return;

        var merged = SubtitleDocumentService.Merge(SubtitleCues[index], SubtitleCues[index + 1]);
        SubtitleCues[index] = merged;
        SubtitleCues.RemoveAt(index + 1);
        SelectedSubtitleCue = merged;
        SubscribeSubtitleCueChanges();
        MarkSubtitleDirty();
    }

    [RelayCommand]
    private void SplitSubtitleCue()
    {
        if (SelectedSubtitleCue == null || SelectedSubtitleCue.DurationSeconds <= 0.3)
            return;

        var index = SubtitleCues.IndexOf(SelectedSubtitleCue);
        if (index < 0)
            return;

        var (left, right) = SubtitleDocumentService.Split(SelectedSubtitleCue);
        SubtitleCues[index] = left;
        SubtitleCues.Insert(index + 1, right);
        SelectedSubtitleCue = left;
        SubscribeSubtitleCueChanges();
        MarkSubtitleDirty();
    }

    [RelayCommand]
    private void ExportEditedSubtitles()
    {
        SaveEditedSubtitles();
    }

    [RelayCommand]
    private void SaveEditedSubtitles()
    {
        if (SubtitleCues.Count == 0)
            return;

        if (!ValidateSubtitleCues())
            return;

        var path = string.IsNullOrWhiteSpace(EditedSubtitleFilePath)
            ? Path.Combine(ResolveOutputDirectory(), "subtitles", $"edited_{DateTime.Now:yyyyMMdd_HHmmss}.srt")
            : EditedSubtitleFilePath;

        SubtitleDocumentService.SaveSrt(path, SubtitleCues);
        EditedSubtitleFilePath = path;
        SubtitleFilePath = path;
        EnableAutoSubtitles = true;
        EnableAiGeneratedSubtitles = false;
        GeneratedSubtitleFilePath = string.Empty;
        if (SelectedTask != null)
        {
            SelectedTask.EditedSubtitlePath = path;
            SelectedTask.IsModified = true;
            SelectedTask.NeedsPreviewRefresh = true;
        }

        IsSubtitleDirty = false;
        Log($"已保存编辑字幕并设为当前任务字幕: {path}");
    }

    [RelayCommand]
    private void OffsetSubtitles()
    {
        if (SubtitleCues.Count == 0 || Math.Abs(SubtitleTimeOffsetSeconds) <= 0.001)
            return;

        foreach (var cue in SubtitleCues)
        {
            cue.StartSeconds = Math.Max(0, cue.StartSeconds + SubtitleTimeOffsetSeconds);
            cue.EndSeconds = Math.Max(0, cue.EndSeconds + SubtitleTimeOffsetSeconds);
        }

        MarkSubtitleDirty();
    }

    private bool AutoSaveDirtySubtitlesIfNeeded()
    {
        if (!IsSubtitleDirty)
            return true;

        SaveEditedSubtitles();
        return !IsSubtitleDirty;
    }

    private void SubscribeSubtitleCueChanges()
    {
        foreach (var cue in SubtitleCues)
        {
            cue.PropertyChanged -= OnSubtitleCueChanged;
            cue.PropertyChanged += OnSubtitleCueChanged;
        }
    }

    private void OnSubtitleCueChanged(object? sender, PropertyChangedEventArgs e)
    {
        MarkSubtitleDirty();
    }

    private void MarkSubtitleDirty()
    {
        IsSubtitleDirty = true;
        ValidateSubtitleCues();
    }

    private bool ValidateSubtitleCues()
    {
        var issues = new List<string>();
        var ordered = SubtitleCues.OrderBy(c => c.StartSeconds).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var cue = ordered[i];
            if (string.IsNullOrWhiteSpace(cue.Text))
                issues.Add($"第 {i + 1} 条为空文本");
            if (cue.EndSeconds <= cue.StartSeconds)
                issues.Add($"第 {i + 1} 条结束时间不大于开始时间");
            if (i > 0 && cue.StartSeconds < ordered[i - 1].EndSeconds)
                issues.Add($"第 {i} / {i + 1} 条时间重叠");
        }

        SubtitleValidationText = issues.Count == 0
            ? (SubtitleCues.Count == 0 ? "暂无字幕" : "字幕时间有效")
            : string.Join("；", issues.Take(3));
        return issues.Count == 0;
    }

    private string? ResolveCurrentSubtitleSourcePath()
    {
        if (SelectedTask is { EditedSubtitlePath: { Length: > 0 } taskSubtitle } && File.Exists(taskSubtitle))
            return taskSubtitle;
        if (!string.IsNullOrWhiteSpace(EditedSubtitleFilePath) && File.Exists(EditedSubtitleFilePath))
            return EditedSubtitleFilePath;
        if (!string.IsNullOrWhiteSpace(GeneratedSubtitleFilePath) && File.Exists(GeneratedSubtitleFilePath))
            return GeneratedSubtitleFilePath;
        if (!string.IsNullOrWhiteSpace(SubtitleFilePath) && File.Exists(SubtitleFilePath))
            return SubtitleFilePath;

        var task = SelectedTask ?? Tasks.FirstOrDefault(t => t.MixPlan?.Segments.Count > 0);
        var firstSegment = task?.MixPlan?.Segments.FirstOrDefault();
        if (firstSegment == null)
            return null;

        var directory = Path.GetDirectoryName(firstSegment.MediaPath);
        var stem = Path.GetFileNameWithoutExtension(firstSegment.MediaPath);
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(stem))
            return null;

        foreach (var ext in new[] { ".edited.srt", ".ai.srt", ".srt", ".vtt" })
        {
            var candidate = Path.Combine(directory, stem + ext);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private string BuildEditedSubtitlePath(string sourcePath)
    {
        var directory = Path.Combine(ResolveOutputDirectory(), "subtitles");
        var stem = Path.GetFileNameWithoutExtension(sourcePath);
        return Path.Combine(directory, $"{stem}.edited.srt");
    }

    private void RefreshEditableSegments()
    {
        EditableSegments.Clear();
        var task = SelectedTask;
        if (task?.MixPlan == null)
        {
            SelectedEditableSegment = null;
            OnPropertyChanged(nameof(HasEditableSegments));
            RefreshTimelineSnapState();
            return;
        }

        for (var i = 0; i < task.MixPlan.Segments.Count; i++)
        {
            var segment = task.MixPlan.Segments[i];
            var material = ResolveVideoMaterial(segment.MediaPath);
            EditableSegments.Add(new EditableClipSegmentItem
            {
                Index = i + 1,
                OriginalIndex = i,
                MediaPath = segment.MediaPath,
                SourceStartSeconds = segment.SourceStartSeconds,
                SourceEndSeconds = segment.SourceEndSeconds,
                SourceDurationSeconds = material?.Duration > 0 ? material.Duration : Math.Max(segment.SourceEndSeconds, segment.SourceStartSeconds),
                ThumbnailPath = material?.ThumbnailPath ?? string.Empty,
                SlotIndex = segment.SlotIndex,
                SlotRole = segment.SlotRole ?? string.Empty,
                SlotPurpose = segment.SlotPurpose ?? string.Empty,
                Locked = segment.Locked
            });
        }

        SelectedEditableSegment = EditableSegments.FirstOrDefault();
        OnPropertyChanged(nameof(HasEditableSegments));
        RefreshTimelineSnapState();
    }

    [RelayCommand]
    private void MoveSegmentUp() => MoveSelectedSegment(-1);

    [RelayCommand]
    private void MoveSegmentDown() => MoveSelectedSegment(1);

    [RelayCommand]
    private void SelectTimelineSegment(TimelineSegmentItem? segment)
    {
        if (segment == null)
            return;

        SelectedEditableSegment = EditableSegments.FirstOrDefault(item => item.OriginalIndex == segment.OriginalIndex)
            ?? EditableSegments.ElementAtOrDefault(segment.OriginalIndex);
    }

    [RelayCommand]
    private void ToggleSelectedSegmentLock()
    {
        if (SelectedEditableSegment == null)
            return;

        SelectedEditableSegment.Locked = !SelectedEditableSegment.Locked;
        ApplySegmentEditsCore("锁定/解锁片段", captureHistory: true);
    }

    partial void OnSelectedEditableSegmentChanged(EditableClipSegmentItem? value)
    {
        RefreshTimelineSnapState();
    }

    [RelayCommand]
    private void DeleteSegment()
    {
        if (SelectedEditableSegment == null || SelectedTask?.MixPlan == null)
            return;

        var index = EditableSegments.IndexOf(SelectedEditableSegment);
        if (index < 0 || SelectedTask.MixPlan.Segments.Count <= 1)
            return;

        AddTimelineUndoSnapshot("删除片段");
        SelectedTask.MixPlan.Segments.RemoveAt(index);
        RebuildPlanAfterSegmentEdit(SelectedTask);
    }

    [RelayCommand]
    private void ApplySegmentEdits()
    {
        ApplySegmentEditsCore("应用片段微调", captureHistory: true);
    }

    private void ApplySegmentEditsCore(string action, bool captureHistory)
    {
        if (SelectedTask?.MixPlan == null)
            return;

        if (captureHistory)
            AddTimelineUndoSnapshot(action);

        for (var i = 0; i < EditableSegments.Count && i < SelectedTask.MixPlan.Segments.Count; i++)
        {
            var edit = EditableSegments[i];
            var segment = SelectedTask.MixPlan.Segments[i];
            var sourceDuration = edit.SourceDurationSeconds > 0 ? edit.SourceDurationSeconds : double.MaxValue;
            var start = Math.Clamp(edit.SourceStartSeconds, 0, Math.Max(0, sourceDuration - 0.2));
            var end = Math.Clamp(edit.SourceEndSeconds, start + 0.2, sourceDuration);
            segment.SourceStartSeconds = start;
            segment.SourceEndSeconds = end;
            segment.Locked = edit.Locked;
        }

        RebuildPlanAfterSegmentEdit(SelectedTask);
        Log($"已应用片段微调: {SelectedTask.TaskId}");
    }

    [RelayCommand(CanExecute = nameof(CanSnapSelectedSegmentToRhythm))]
    private void SnapSelectedSegmentToRhythm()
    {
        if (SelectedTask?.MixPlan == null || SelectedEditableSegment == null)
            return;

        var task = SelectedTask;
        var index = EditableSegments.IndexOf(SelectedEditableSegment);
        if (index < 0 || index >= EditableSegments.Count - 1)
        {
            TimelineSnapStatusText = "最后一个片段没有后续节拍切点可吸附";
            return;
        }

        var rhythmPoints = task.MixPlan.RhythmPoints
            .Where(point => point > 0)
            .OrderBy(point => point)
            .ToList();
        if (rhythmPoints.Count == 0)
        {
            TimelineSnapStatusText = "当前任务没有可用节拍切点";
            return;
        }

        var previousOutputSeconds = EditableSegments
            .Take(index)
            .Sum(item => Math.Max(0.2, item.DurationSeconds));
        var currentOutputEndSeconds = previousOutputSeconds + Math.Max(0.2, SelectedEditableSegment.DurationSeconds);
        var maxOffset = Math.Clamp(BeatSyncMaxOffsetSeconds, 0.05, 1.5);
        var nearestCut = AudioBeatPlanner.FindNearestBeatPoint(currentOutputEndSeconds, rhythmPoints, maxOffset);

        if (Math.Abs(nearestCut - currentOutputEndSeconds) <= 0.001)
        {
            TimelineSnapStatusText = $"未找到 {maxOffset:F2}s 范围内的节拍切点";
            return;
        }

        var snappedDuration = nearestCut - previousOutputSeconds;
        if (snappedDuration < 0.2)
        {
            TimelineSnapStatusText = "最近节拍点会导致片段过短，未吸附";
            return;
        }

        var sourceDuration = SelectedEditableSegment.SourceDurationSeconds > 0
            ? SelectedEditableSegment.SourceDurationSeconds
            : double.MaxValue;
        var snappedEnd = Math.Clamp(
            SelectedEditableSegment.SourceStartSeconds + snappedDuration,
            SelectedEditableSegment.SourceStartSeconds + 0.2,
            sourceDuration);
        if (Math.Abs(snappedEnd - SelectedEditableSegment.SourceEndSeconds) <= 0.001)
        {
            TimelineSnapStatusText = "当前片段终点已经对齐最近节拍切点";
            return;
        }

        AddTimelineUndoSnapshot("时间线吸附");
        SelectedEditableSegment.SourceEndSeconds = snappedEnd;
        ApplySegmentEditsCore("时间线吸附", captureHistory: false);

        var preservedRhythmPoints = rhythmPoints.ToList();
        while (preservedRhythmPoints.Count <= index)
            preservedRhythmPoints.Add(nearestCut);
        preservedRhythmPoints[index] = nearestCut;
        task.MixPlan!.RhythmPoints = preservedRhythmPoints;
        SelectedEditableSegment = EditableSegments.ElementAtOrDefault(index);

        TimelineSnapStatusText = $"已将片段 {index + 1} 终点吸附到 {nearestCut:F2}s 节拍切点";
        RefreshTimelineSnapState(keepCurrentMessage: true);
        RefreshTimelinePresentation();
        Log($"时间线吸附：task={task.TaskId}, segment={index + 1}, cut={nearestCut:F2}s");
    }

    [RelayCommand]
    private async Task RegenerateCurrentTaskPreview()
    {
        ApplySegmentEditsCore("应用片段微调", captureHistory: true);
        await GeneratePreviewCommand.ExecuteAsync(null);
        if (SelectedTask != null)
            SelectedTask.NeedsPreviewRefresh = false;
    }

    private void MoveSelectedSegment(int direction)
    {
        if (SelectedEditableSegment == null || SelectedTask?.MixPlan == null)
            return;

        var index = EditableSegments.IndexOf(SelectedEditableSegment);
        var target = index + direction;
        if (index < 0 || target < 0 || target >= EditableSegments.Count)
            return;

        AddTimelineUndoSnapshot(direction < 0 ? "上移片段" : "下移片段");
        (SelectedTask.MixPlan.Segments[index], SelectedTask.MixPlan.Segments[target]) =
            (SelectedTask.MixPlan.Segments[target], SelectedTask.MixPlan.Segments[index]);
        RebuildPlanAfterSegmentEdit(SelectedTask);
        SelectedEditableSegment = EditableSegments.ElementAtOrDefault(target);
    }

    private void RebuildPlanAfterSegmentEdit(MixTask task, bool preserveRhythmPoints = false)
    {
        if (task.MixPlan == null)
            return;

        for (var i = 0; i < task.MixPlan.Segments.Count; i++)
            task.MixPlan.Segments[i].Order = i;

        task.MixPlan.Transitions = task.MixPlan.Transitions
            .Where(t => t.SegmentIndex >= 0 && t.SegmentIndex < Math.Max(0, task.MixPlan.Segments.Count - 1))
            .ToList();
        if (!preserveRhythmPoints)
            task.MixPlan.RhythmPoints.Clear();
        task.PreviewPath = null;
        task.QualityCheck = null;
        task.IsModified = true;
        task.NeedsPreviewRefresh = true;
        if (!string.IsNullOrWhiteSpace(task.OutputPath))
            _qualityCheckByOutputPath.Remove(task.OutputPath);

        RefreshEditableSegments();
        RefreshTimelinePresentation();
        RefreshTaskDashboard();
        RefreshTimelineEditHistoryState();
    }

    [RelayCommand(CanExecute = nameof(CanUndoTimelineEdit))]
    private void UndoTimelineEdit()
    {
        if (SelectedTask?.MixPlan == null || _timelineUndoHistory.Count == 0)
            return;

        var task = SelectedTask;
        var snapshot = _timelineUndoHistory[^1];
        if (!string.Equals(snapshot.TaskId, task.TaskId, StringComparison.Ordinal))
        {
            ClearTimelineEditHistory();
            return;
        }

        _timelineUndoHistory.RemoveAt(_timelineUndoHistory.Count - 1);
        _timelineRedoHistory.Add(CaptureTimelineSnapshot(task, snapshot.Action));
        RestoreTimelineSnapshot(task, snapshot);
        TimelineEditHistoryStatusText = $"已撤销：{snapshot.Action}";
        RefreshTimelineEditHistoryState(keepCurrentMessage: true);
    }

    private bool CanUndoTimelineEdit() => SelectedTask != null &&
        _timelineUndoHistory.Any(snapshot => string.Equals(snapshot.TaskId, SelectedTask.TaskId, StringComparison.Ordinal));

    [RelayCommand(CanExecute = nameof(CanRedoTimelineEdit))]
    private void RedoTimelineEdit()
    {
        if (SelectedTask?.MixPlan == null || _timelineRedoHistory.Count == 0)
            return;

        var task = SelectedTask;
        var snapshot = _timelineRedoHistory[^1];
        if (!string.Equals(snapshot.TaskId, task.TaskId, StringComparison.Ordinal))
        {
            ClearTimelineEditHistory();
            return;
        }

        _timelineRedoHistory.RemoveAt(_timelineRedoHistory.Count - 1);
        _timelineUndoHistory.Add(CaptureTimelineSnapshot(task, snapshot.Action));
        RestoreTimelineSnapshot(task, snapshot);
        TimelineEditHistoryStatusText = $"已重做：{snapshot.Action}";
        RefreshTimelineEditHistoryState(keepCurrentMessage: true);
    }

    private bool CanRedoTimelineEdit() => SelectedTask != null &&
        _timelineRedoHistory.Any(snapshot => string.Equals(snapshot.TaskId, SelectedTask.TaskId, StringComparison.Ordinal));

    private void AddTimelineUndoSnapshot(string action)
    {
        if (_suppressTimelineHistoryCapture || SelectedTask?.MixPlan == null)
            return;

        _timelineUndoHistory.Add(CaptureTimelineSnapshot(SelectedTask, action));
        if (_timelineUndoHistory.Count > TimelineEditHistoryLimit)
            _timelineUndoHistory.RemoveAt(0);
        _timelineRedoHistory.Clear();
        TimelineEditHistoryStatusText = $"可撤销：{action}";
        RefreshTimelineEditHistoryState(keepCurrentMessage: true);
    }

    private TimelineEditSnapshot CaptureTimelineSnapshot(MixTask task, string action)
    {
        var selectedIndex = SelectedEditableSegment == null ? -1 : EditableSegments.IndexOf(SelectedEditableSegment);
        return new TimelineEditSnapshot(
            task.TaskId,
            action,
            task.MixPlan?.Segments.Select(CloneClipSegment).ToList() ?? new List<ClipSegment>(),
            task.MixPlan?.Transitions.Select(CloneTimelineTransitionHint).ToList() ?? new List<TransitionHint>(),
            task.MixPlan?.RhythmPoints.ToList() ?? new List<double>(),
            selectedIndex);
    }

    private void RestoreTimelineSnapshot(MixTask task, TimelineEditSnapshot snapshot)
    {
        if (task.MixPlan == null)
            return;

        _suppressTimelineHistoryCapture = true;
        try
        {
            task.MixPlan.Segments = snapshot.Segments.Select(CloneClipSegment).ToList();
            task.MixPlan.Transitions = snapshot.Transitions.Select(CloneTimelineTransitionHint).ToList();
            task.MixPlan.RhythmPoints = snapshot.RhythmPoints.ToList();
            RebuildPlanAfterSegmentEdit(task, preserveRhythmPoints: true);
            SelectedEditableSegment = EditableSegments.ElementAtOrDefault(snapshot.SelectedIndex) ?? EditableSegments.FirstOrDefault();
            RefreshTimelineEditHistoryState(keepCurrentMessage: true);
        }
        finally
        {
            _suppressTimelineHistoryCapture = false;
        }
    }

    private void ClearTimelineEditHistory()
    {
        _timelineUndoHistory.Clear();
        _timelineRedoHistory.Clear();
        TimelineEditHistoryStatusText = "撤销/重做仅覆盖当前任务的时间线片段编辑";
        RefreshTimelineEditHistoryState(keepCurrentMessage: true);
    }

    private void RefreshTimelineEditHistoryState(bool keepCurrentMessage = false)
    {
        UndoTimelineEditCommand.NotifyCanExecuteChanged();
        RedoTimelineEditCommand.NotifyCanExecuteChanged();

        if (keepCurrentMessage)
            return;

        TimelineEditHistoryStatusText = _timelineUndoHistory.Count > 0
            ? $"可撤销 {_timelineUndoHistory.Count} 步，可重做 {_timelineRedoHistory.Count} 步"
            : "撤销/重做仅覆盖当前任务的时间线片段编辑";
    }

    private static TransitionHint CloneTimelineTransitionHint(TransitionHint hint) => new()
    {
        SegmentIndex = hint.SegmentIndex,
        TransitionType = hint.TransitionType,
        DurationSeconds = hint.DurationSeconds
    };

    private sealed record TimelineEditSnapshot(
        string TaskId,
        string Action,
        List<ClipSegment> Segments,
        List<TransitionHint> Transitions,
        List<double> RhythmPoints,
        int SelectedIndex);

    private bool CanSnapSelectedSegmentToRhythm()
    {
        if (SelectedTask?.MixPlan == null || SelectedEditableSegment == null)
            return false;

        var index = EditableSegments.IndexOf(SelectedEditableSegment);
        return index >= 0 &&
            index < EditableSegments.Count - 1 &&
            SelectedTask.MixPlan.RhythmPoints.Count > 0;
    }

    private void RefreshTimelineSnapState(bool keepCurrentMessage = false)
    {
        SnapSelectedSegmentToRhythmCommand.NotifyCanExecuteChanged();
        if (keepCurrentMessage)
            return;

        if (SelectedTask?.MixPlan?.RhythmPoints.Count > 0)
        {
            TimelineSnapStatusText = CanSnapSelectedSegmentToRhythm()
                ? $"可吸附到最近节拍切点，阈值 {Math.Clamp(BeatSyncMaxOffsetSeconds, 0.05, 1.5):F2}s"
                : "最后一个片段没有后续节拍切点可吸附";
            return;
        }

        TimelineSnapStatusText = "当前任务没有可用节拍切点";
    }

    [RelayCommand]
    private async Task GenerateLongVideoCandidates()
    {
        var targetDuration = LongVideoTargetDurationIndex switch
        {
            0 => 15.0,
            2 => 60.0,
            _ => 30.0
        };

        // 节奏点必须能对应到当前长视频源，否则会把其他任务/BGM 的切点错配到候选评分。
        var beatPoints = Array.Empty<double>();
        var candidates = new ShortVideoCandidateService().BuildCandidates(
            VideoMaterials,
            _analysisResults,
            _scoredCandidatePool,
            SubtitleCues,
            beatPoints,
            targetDuration,
            Math.Max(OutputCount, 8));

        ShortVideoCandidates = new ObservableCollection<ShortVideoCandidate>(candidates);
        SelectedShortVideoCandidate = ShortVideoCandidates.FirstOrDefault();
        LongVideoCandidateStatus = ShortVideoCandidates.Count == 0
            ? "未找到足够长的长视频素材"
            : $"已生成 {ShortVideoCandidates.Count} 个 {targetDuration:F0}s 分析候选";
        OnPropertyChanged(nameof(HasShortVideoCandidates));
        if (ShortVideoCandidates.Count > 0)
            await GenerateLongVideoCandidateThumbnailsAsync(ShortVideoCandidates);
    }

    private async Task GenerateLongVideoCandidateThumbnailsAsync(IEnumerable<ShortVideoCandidate> candidates)
    {
        var items = candidates
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate.SourcePath) && File.Exists(candidate.SourcePath))
            .ToList();
        if (items.Count == 0)
            return;

        var executor = new FfmpegExecutor(_ffEnv);
        var outputDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "candidate-thumbnails");
        foreach (var candidate in items)
        {
            try
            {
                var thumbnailPath = BuildLongVideoCandidateThumbnailPath(outputDir, candidate);
                var extracted = await executor.ExtractFrameAsync(
                    candidate.SourcePath,
                    thumbnailPath,
                    Math.Max(0.1, candidate.StartSeconds));
                if (string.IsNullOrWhiteSpace(extracted) || !File.Exists(extracted))
                    continue;

                candidate.ThumbnailPath = extracted;
            }
            catch (Exception ex)
            {
                Log($"长视频候选缩略图生成失败: {Path.GetFileName(candidate.SourcePath)} {candidate.StartSeconds:F1}s | {ex.GetType().Name}: {ex.Message}");
            }
        }

        ShortVideoCandidates = new ObservableCollection<ShortVideoCandidate>(ShortVideoCandidates);
        SelectedShortVideoCandidate ??= ShortVideoCandidates.FirstOrDefault();
    }

    private static string BuildLongVideoCandidateThumbnailPath(string outputDir, ShortVideoCandidate candidate)
    {
        var hashInput = $"{candidate.SourcePath.ToLowerInvariant()}|{candidate.StartSeconds:F2}|{candidate.DurationSeconds:F2}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)))[..16];
        return Path.Combine(outputDir, $"{hash}.jpg");
    }

    [RelayCommand]
    private void AddLongVideoCandidatesToTasks()
    {
        if (ShortVideoCandidates.Count == 0)
            return;

        var timestamp = DateTime.Now;
        foreach (var candidate in ShortVideoCandidates)
        {
            var media = ResolveVideoMaterial(candidate.SourcePath);
            var fileName = $"short_{candidate.DurationSeconds:F0}s_{Tasks.Count + 1:00}_{timestamp:HHmmss}.mp4";
            Tasks.Add(new MixTask
            {
                MixPlan = new MixPlan
                {
                    Segments = new List<ClipSegment>
                    {
                        new()
                        {
                            MediaId = candidate.SourcePath,
                            MediaPath = candidate.SourcePath,
                            SourceStartSeconds = candidate.StartSeconds,
                            SourceEndSeconds = candidate.StartSeconds + candidate.DurationSeconds,
                            Order = 0,
                            RenderSeed = BuildSegmentRenderSeed(candidate.SourcePath, candidate.StartSeconds, candidate.DurationSeconds, 0),
                            HasAudio = media?.HasAudio != false
                        }
                    }
                },
                AudioSettings = BuildAudioSettings(),
                OutputPath = Path.GetFullPath(Path.Combine(ResolveOutputDirectory(), fileName)),
                Status = Core.Enums.TaskStatus.Pending
            });
        }

        HasTasks = Tasks.Count > 0;
        RefreshTaskDashboard();
        Log($"长视频候选已加入任务队列: {ShortVideoCandidates.Count} 条");
    }

    private void ApplyPublishingPresetByIndex(int index)
    {
        var presets = PlatformPublishingPreset.BuiltIn;
        var preset = presets[Math.Clamp(index, 0, presets.Count - 1)];
        PlatformSafeAreaText = $"{preset.Name} {preset.AspectRatioText} {preset.Width}x{preset.Height}。{preset.SafeAreaHint} {preset.CoverHint}";
        (PlatformSafeAreaPreviewWidth, PlatformSafeAreaPreviewHeight) = ComputeSafeAreaPreviewSize(preset.Width, preset.Height);
        PlatformSafeAreaOverlays = new ObservableCollection<SafeAreaOverlayItem>(
            preset.SafeAreas.Select(a => SafeAreaOverlayItem.FromModel(a, PlatformSafeAreaPreviewWidth, PlatformSafeAreaPreviewHeight)));
        RefreshCoverRiskText();
        OnPropertyChanged(nameof(HasPlatformSafeAreaOverlays));
        ApplyPlatformPresetCommand.Execute(preset.Key);
    }

    private static (double width, double height) ComputeSafeAreaPreviewSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return (160, 240);

        const double maxWidth = 180;
        const double maxHeight = 240;
        var ratio = width / (double)height;
        var previewWidth = maxHeight * ratio;
        var previewHeight = maxHeight;
        if (previewWidth > maxWidth)
        {
            previewWidth = maxWidth;
            previewHeight = maxWidth / ratio;
        }

        return (Math.Round(previewWidth, 1), Math.Round(previewHeight, 1));
    }

    [RelayCommand]
    private async Task ExtractCoverFrame()
    {
        var sourcePath = ResolveCoverSourcePath();
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return;

        var coverDir = Path.Combine(ResolveOutputDirectory(), "covers");
        var coverPath = Path.Combine(coverDir, $"{Path.GetFileNameWithoutExtension(sourcePath)}_cover.jpg");
        var at = PositionSeconds > 0 ? PositionSeconds : 1.0;
        VideoPipelineLog.Write("Cover.ExtractFrame.start", $"source={sourcePath} output={coverPath} at={at:F2}");
        var extracted = await new FfmpegExecutor(_ffEnv).ExtractFrameAsync(sourcePath, coverPath, at);
        if (string.IsNullOrWhiteSpace(extracted))
        {
            VideoPipelineLog.Write("Cover.ExtractFrame.failed", $"source={sourcePath} output={coverPath} at={at:F2}");
            return;
        }

        CoverImagePath = extracted;
        VideoPipelineLog.Write("Cover.ExtractFrame.done", $"source={sourcePath} output={extracted} at={at:F2}");
        SelectedCoverCandidate = new CoverCandidateItem { ImagePath = extracted, TimestampSeconds = at, Score = 80, Reason = "当前预览帧" };
        Log($"已抽帧封面: {CoverImagePath}");
    }

    [RelayCommand]
    private async Task GenerateCoverCandidates()
    {
        CoverCandidates.Clear();
        var sourcePath = ResolveCoverSourcePath();
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return;

        var media = ResolveVideoMaterial(sourcePath);
        var duration = media?.Duration > 0 ? media.Duration : DurationSeconds;
        if (duration <= 0)
            duration = 30;

        var coverDir = Path.Combine(ResolveOutputDirectory(), "covers");
        var executor = new FfmpegExecutor(_ffEnv);
        var sampleCount = 8;
        VideoPipelineLog.Write("Cover.GenerateCandidates.start", $"source={sourcePath} duration={duration:F2} samples={sampleCount}");
        for (var i = 0; i < sampleCount; i++)
        {
            var at = Math.Clamp(duration * (i + 1) / (sampleCount + 1), 0.5, Math.Max(0.5, duration - 0.5));
            var path = Path.Combine(coverDir, $"{Path.GetFileNameWithoutExtension(sourcePath)}_cover_{i + 1:00}.jpg");
            VideoPipelineLog.Write("Cover.GenerateCandidates.extract.start", $"index={i + 1} at={at:F2} output={path}");
            var extracted = await executor.ExtractFrameAsync(sourcePath, path, at);
            if (string.IsNullOrWhiteSpace(extracted) || !File.Exists(extracted))
            {
                VideoPipelineLog.Write("Cover.GenerateCandidates.extract.failed", $"index={i + 1} at={at:F2} output={path}");
                continue;
            }

            var score = ScoreCoverFrame(extracted, out var reason);
            VideoPipelineLog.Write("Cover.GenerateCandidates.score", $"index={i + 1} score={score:F1} reason={reason} output={extracted}");
            if (score < 35)
                continue;

            CoverCandidates.Add(new CoverCandidateItem
            {
                ImagePath = extracted,
                TimestampSeconds = at,
                Score = score,
                Reason = reason
            });
        }

        var ordered = CoverCandidates.OrderByDescending(c => c.Score).Take(8).ToList();
        CoverCandidates = new ObservableCollection<CoverCandidateItem>(ordered);
        SelectedCoverCandidate = CoverCandidates.FirstOrDefault();
        if (SelectedCoverCandidate != null)
            CoverImagePath = SelectedCoverCandidate.ImagePath;
        OnPropertyChanged(nameof(HasCoverCandidates));
        VideoPipelineLog.Write("Cover.GenerateCandidates.done", $"source={sourcePath} kept={CoverCandidates.Count}");
        Log($"已生成封面候选: {CoverCandidates.Count} 张");
    }

    [RelayCommand]
    private async Task ExportCoverImage()
    {
        if (SelectedCoverCandidate != null)
            CoverImagePath = SelectedCoverCandidate.ImagePath;
        if (string.IsNullOrWhiteSpace(CoverImagePath) || !File.Exists(CoverImagePath))
            await ExtractCoverFrame();

        if (string.IsNullOrWhiteSpace(CoverImagePath) || !File.Exists(CoverImagePath))
            return;

        var preset = PlatformPublishingPreset.BuiltIn[Math.Clamp(PublishingPlatformIndex, 0, PlatformPublishingPreset.BuiltIn.Count - 1)];
        var output = Path.Combine(
            ResolveOutputDirectory(),
            "covers",
            $"{Path.GetFileNameWithoutExtension(CoverImagePath)}_{preset.Key}_title.jpg");
        VideoPipelineLog.Write("Cover.Export.start", $"input={CoverImagePath} output={output} platform={preset.Key} size={preset.Width}x{preset.Height} title={!string.IsNullOrWhiteSpace(CoverTitleText)}");
        if (string.IsNullOrWhiteSpace(CoverTitleText))
        {
            await CoverTitleRenderer.RenderAsync(CoverImagePath, output, string.Empty, preset.Width, preset.Height);
        }
        else
        {
            await CoverTitleRenderer.RenderAsync(
                CoverImagePath,
                output,
                CoverTitleText,
                preset.Width,
                preset.Height,
                CoverTitlePositionIndex,
                CoverTitleFontSize,
                CoverTitleColor,
                CoverTitleStrokeColor,
                CoverTitleUseBackgroundBar);
        }

        CoverImagePath = output;
        RefreshCoverRiskText();
        VideoPipelineLog.Write("Cover.Export.done", $"output={output}");
        Log($"已导出封面: {output}");
    }

    private bool CanOpenCoverPreview()
        => HasOpenableCoverImage;

    [RelayCommand(CanExecute = nameof(CanOpenCoverPreview))]
    private void OpenCoverPreview()
    {
        if (!HasOpenableCoverImage)
            return;

        var window = new Views.FullscreenCoverWindow
        {
            Owner = Application.Current?.MainWindow,
            DataContext = this
        };
        window.ShowDialog();
    }

    partial void OnSelectedCoverCandidateChanged(CoverCandidateItem? value)
    {
        if (value != null)
            CoverImagePath = value.ImagePath;
        OnPropertyChanged(nameof(SelectedCoverCandidateInfo));
    }

    partial void OnCoverImagePathChanged(string value)
    {
        OnPropertyChanged(nameof(HasCoverImage));
        OnPropertyChanged(nameof(HasOpenableCoverImage));
        OnPropertyChanged(nameof(CoverPreviewStatusText));
        OpenCoverPreviewCommand.NotifyCanExecuteChanged();
    }

    partial void OnCoverTitleTextChanged(string value) => RefreshCoverRiskText();

    partial void OnCoverTitlePositionIndexChanged(int value) => RefreshCoverRiskText();

    private string? ResolveCoverSourcePath()
    {
        return ResolvePlayableTaskOutputPath(SelectedTask ?? Tasks.FirstOrDefault(t => t.Status == Core.Enums.TaskStatus.Succeeded) ?? new MixTask())
               ?? SelectedTask?.MixPlan?.Segments.FirstOrDefault()?.MediaPath
               ?? VideoMaterials.FirstOrDefault()?.Path;
    }

    private static double ScoreCoverFrame(string imagePath, out string reason)
    {
        reason = "画面稳定";
        using var bitmap = SKBitmap.Decode(imagePath);
        if (bitmap == null)
        {
            reason = "无法读取";
            return 0;
        }

        if (OutputQualityChecker.IsBlackOrSolid(bitmap))
        {
            reason = "疑似黑屏/纯色";
            return 10;
        }

        var samples = new List<double>();
        var stepX = Math.Max(1, bitmap.Width / 24);
        var stepY = Math.Max(1, bitmap.Height / 24);
        for (var y = 0; y < bitmap.Height; y += stepY)
        {
            for (var x = 0; x < bitmap.Width; x += stepX)
            {
                var c = bitmap.GetPixel(x, y);
                samples.Add((c.Red + c.Green + c.Blue) / 3.0);
            }
        }

        var avg = samples.Count > 0 ? samples.Average() : 0;
        var score = 70.0;
        if (avg is > 45 and < 220)
            score += 15;
        reason = avg < 35 ? "偏暗但可用" : "避开黑屏/纯色";
        return Math.Clamp(score, 0, 100);
    }

    private void RefreshCoverRiskText()
    {
        var preset = PlatformPublishingPreset.BuiltIn[Math.Clamp(PublishingPlatformIndex, 0, PlatformPublishingPreset.BuiltIn.Count - 1)];
        var titleRisk = !string.IsNullOrWhiteSpace(CoverTitleText) && CoverTitlePositionIndex == 2 &&
                        preset.SafeAreas.Any(a => a.TopRatio >= 0.75);
        var subtitleRisk = EnableAutoSubtitles && preset.SafeAreas.Any(a => a.TopRatio >= 0.75);
        var watermarkRisk = EnableWatermarkText && preset.SafeAreas.Count > 0;
        var issues = new List<string>();
        if (titleRisk) issues.Add("封面标题可能进入底部危险区");
        if (subtitleRisk) issues.Add("字幕可能进入平台底部风险区");
        if (watermarkRisk) issues.Add("水印请避开半透明安全区");
        CoverRiskText = issues.Count == 0 ? "安全区未发现明显风险" : string.Join("；", issues);
    }
}
