namespace Mixcut.Core.Enums;

public enum TaskStatus
{
    Pending,
    Probing,
    BuildingCommand,
    Queued,
    Running,
    Validating,
    Succeeded,
    Failed,
    Cancelled,
    Retrying,
    Skipped,
    EmptyMaterial
}
