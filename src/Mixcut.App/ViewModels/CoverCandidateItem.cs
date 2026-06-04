namespace Mixcut.App.ViewModels;

public sealed class CoverCandidateItem
{
    public string ImagePath { get; set; } = string.Empty;

    public double TimestampSeconds { get; set; }

    public double Score { get; set; }

    public string Reason { get; set; } = string.Empty;

    public string DisplayText => $"{TimestampSeconds:F1}s | {Score:F0} | {Reason}";
}
