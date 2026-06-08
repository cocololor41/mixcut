using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace Mixcut.App.ViewModels;

public sealed class EditableClipSegmentItem : INotifyPropertyChanged
{
    private double _sourceStartSeconds;
    private double _sourceEndSeconds;
    private bool _locked;

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Index { get; set; }

    public string MediaPath { get; set; } = string.Empty;

    public string SourceFileName => Path.GetFileName(MediaPath);

    public string ThumbnailPath { get; set; } = string.Empty;

    public bool HasThumbnail => !string.IsNullOrWhiteSpace(ThumbnailPath);

    public double SourceDurationSeconds { get; set; }

    public int? SlotIndex { get; set; }

    public string SlotRole { get; set; } = string.Empty;

    public string SlotPurpose { get; set; } = string.Empty;

    public string SlotSummary => SlotIndex.HasValue
        ? $"S{SlotIndex.Value} {SlotRole}".TrimEnd()
        : string.Empty;

    public double SourceStartSeconds
    {
        get => _sourceStartSeconds;
        set
        {
            if (Math.Abs(_sourceStartSeconds - value) <= 0.001) return;
            _sourceStartSeconds = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DurationSeconds));
        }
    }

    public double SourceEndSeconds
    {
        get => _sourceEndSeconds;
        set
        {
            if (Math.Abs(_sourceEndSeconds - value) <= 0.001) return;
            _sourceEndSeconds = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DurationSeconds));
        }
    }

    public double DurationSeconds => Math.Max(0, SourceEndSeconds - SourceStartSeconds);

    public bool Locked
    {
        get => _locked;
        set
        {
            if (_locked == value) return;
            _locked = value;
            OnPropertyChanged();
        }
    }

    public int OriginalIndex { get; set; }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
