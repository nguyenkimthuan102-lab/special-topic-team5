namespace BrainMemo.Notification.Domain.Enums;

/// <summary>
/// Announcement fan-out status matching <c>ntf_announcement.dispatch_status</c>.
/// </summary>
public enum AnnouncementDispatchStatus
{
    Pending = 0,
    Completed = 1,
}

public static class AnnouncementDispatchStatusExtensions
{
    public static string ToDatabaseValue(this AnnouncementDispatchStatus status) => status switch
    {
        AnnouncementDispatchStatus.Pending => "PENDING",
        AnnouncementDispatchStatus.Completed => "COMPLETED",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported announcement dispatch status."),
    };

    public static AnnouncementDispatchStatus ParseAnnouncementDispatchStatus(string value) => value switch
    {
        "PENDING" => AnnouncementDispatchStatus.Pending,
        "COMPLETED" => AnnouncementDispatchStatus.Completed,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown announcement dispatch status value."),
    };
}
