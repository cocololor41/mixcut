using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Mixcut.Core.Services.Subtitles;

namespace Mixcut.Core.Models.Subtitles;

public sealed class SubtitleCue : INotifyPropertyChanged
{
    private double _startSeconds;
    private double _endSeconds;
    private string _text = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    [JsonPropertyName("start_seconds")]
    public double StartSeconds
    {
        get => _startSeconds;
        set
        {
            var normalized = Math.Max(0, value);
            if (Math.Abs(_startSeconds - normalized) <= 0.001)
                return;

            _startSeconds = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StartText));
            OnPropertyChanged(nameof(DurationSeconds));
        }
    }

    [JsonPropertyName("end_seconds")]
    public double EndSeconds
    {
        get => _endSeconds;
        set
        {
            var normalized = Math.Max(0, value);
            if (Math.Abs(_endSeconds - normalized) <= 0.001)
                return;

            _endSeconds = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(EndText));
            OnPropertyChanged(nameof(DurationSeconds));
        }
    }

    [JsonPropertyName("text")]
    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;

            _text = value;
            OnPropertyChanged();
        }
    }

    [JsonIgnore]
    public double DurationSeconds => Math.Max(0, EndSeconds - StartSeconds);

    [JsonIgnore]
    public string StartText => SubtitleDocumentService.FormatSrtTime(StartSeconds);

    [JsonIgnore]
    public string EndText => SubtitleDocumentService.FormatSrtTime(EndSeconds);

    public SubtitleCue Clone() => new()
    {
        StartSeconds = StartSeconds,
        EndSeconds = EndSeconds,
        Text = Text
    };

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
