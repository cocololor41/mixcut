namespace Mixcut.App.ViewModels;

public sealed class MaterialImportFeedbackItem
{
    public MaterialImportFeedbackItem(
        string kindText,
        string fileName,
        string reason,
        string nextStep,
        string statusBrushHex)
    {
        KindText = kindText;
        FileName = fileName;
        Reason = reason;
        NextStep = nextStep;
        StatusBrushHex = statusBrushHex;
    }

    public string KindText { get; }

    public string FileName { get; }

    public string Reason { get; }

    public string NextStep { get; }

    public string StatusBrushHex { get; }
}
