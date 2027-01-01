namespace BrainMemo.AI.Domain.Enums;

public enum AiModerationScanType
{
    Comment = 0,
    CourseName = 1,
    CourseDescription = 2,
}

/// <summary>
/// Explicit lifecycle state of an AI moderation scan.
/// Failure states (<see cref="PendingRetry"/>, <see cref="Failed"/>) are strictly distinct from
/// <see cref="Completed"/> so AI errors are never treated as safe (<c>KEEP</c>).
/// </summary>
public enum AiModerationScanStatus
{
    Pending = 0,
    Completed = 1,
    PendingRetry = 2,
    Failed = 3,
    Skipped = 4,
}
