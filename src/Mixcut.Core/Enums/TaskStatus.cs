namespace Mixcut.Core.Enums;

public enum TaskStatus
{
    Pending,
    Probing,
    BuildingMixPlan,
    BuildingCommand,
    Queued,
    RenderingVideo,
    ApplyingAudio,
    GeneratingPreview,
    Validating,
    Succeeded,
    Failed,
    Cancelled,
    Retrying,
    Skipped
}
