namespace BrainMemo.Notification.Domain.Enums;

/// <summary>
/// In-app notification categories matching <c>ntf_notification.type</c>.
/// </summary>
public enum NotificationType
{
    EnrollmentInviteJoin = 0,
    Enrollment = 1,
    Comment = 2,
    GradeFeedback = 3,
    NewChapter = 4,
    ReportResult = 5,
    Sanction = 6,
    SystemAnnouncement = 7,
}

public static class NotificationTypeExtensions
{
    public static string ToDatabaseValue(this NotificationType type) => type switch
    {
        NotificationType.EnrollmentInviteJoin => "ENROLLMENT_INVITE_JOIN",
        NotificationType.Enrollment => "ENROLLMENT",
        NotificationType.Comment => "COMMENT",
        NotificationType.GradeFeedback => "GRADE_FEEDBACK",
        NotificationType.NewChapter => "NEW_CHAPTER",
        NotificationType.ReportResult => "REPORT_RESULT",
        NotificationType.Sanction => "SANCTION",
        NotificationType.SystemAnnouncement => "SYSTEM_ANNOUNCEMENT",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported notification type."),
    };

    public static string ToSnakeCaseUpper(this NotificationType type) => type.ToDatabaseValue();

    public static NotificationType ParseNotificationType(string value) => value switch
    {
        "ENROLLMENT_INVITE_JOIN" => NotificationType.EnrollmentInviteJoin,
        "ENROLLMENT" => NotificationType.Enrollment,
        "COMMENT" => NotificationType.Comment,
        "GRADE_FEEDBACK" => NotificationType.GradeFeedback,
        "NEW_CHAPTER" => NotificationType.NewChapter,
        "REPORT_RESULT" => NotificationType.ReportResult,
        "SANCTION" => NotificationType.Sanction,
        "SYSTEM_ANNOUNCEMENT" => NotificationType.SystemAnnouncement,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown notification type value."),
    };
}
