using BrainMemo.Notification.Domain.Enums;
using BrainMemo.SharedKernel.Domain;

namespace BrainMemo.Notification.Domain.Entities;

/// <summary>
/// In-app notification inbox record mapped to <c>ntf_notification</c>.
/// </summary>
public sealed class NotificationItem : AggregateRoot<Guid>
{
    private NotificationItem()
    {
    }

    private NotificationItem(
        Guid id,
        Guid recipientUserId,
        NotificationType type,
        string payload,
        Guid sourceEventId,
        Guid? announcementId,
        DateTimeOffset createdAt)
        : base(id)
    {
        RecipientUserId = recipientUserId;
        Type = type;
        Payload = payload;
        SourceEventId = sourceEventId;
        AnnouncementId = announcementId;
        CreatedAt = createdAt;
    }

    public Guid RecipientUserId { get; private set; }

    public NotificationType Type { get; private set; }

    public string Payload { get; private set; } = "{}";

    public string PayloadJson => Payload;

    public Guid SourceEventId { get; private set; }

    public Guid? AnnouncementId { get; private set; }

    public Announcement? Announcement { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static NotificationItem Create(
        Guid id,
        Guid recipientUserId,
        NotificationType type,
        string payloadJson,
        Guid sourceEventId,
        Guid? announcementId,
        DateTimeOffset utcNow)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Notification id cannot be empty.", nameof(id));
        }

        if (recipientUserId == Guid.Empty)
        {
            throw new ArgumentException("Recipient user id cannot be empty.", nameof(recipientUserId));
        }

        if (sourceEventId == Guid.Empty)
        {
            throw new ArgumentException("Source event id cannot be empty.", nameof(sourceEventId));
        }

        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            throw new ArgumentException("Payload JSON cannot be empty.", nameof(payloadJson));
        }

        bool isAnnouncement = type == NotificationType.SystemAnnouncement;
        if (isAnnouncement != announcementId.HasValue)
        {
            throw new ArgumentException(
                "AnnouncementId must be provided if and only if notification type is SYSTEM_ANNOUNCEMENT.",
                nameof(announcementId));
        }

        if (announcementId.HasValue && announcementId.Value == Guid.Empty)
        {
            throw new ArgumentException("Announcement id cannot be empty.", nameof(announcementId));
        }

        return new NotificationItem(
            id,
            recipientUserId,
            type,
            payloadJson,
            sourceEventId,
            announcementId,
            utcNow);
    }

    public void MarkRead(DateTimeOffset utcNow)
    {
        ReadAt ??= utcNow;
    }

    public void MarkAsRead(DateTimeOffset utcNow) => MarkRead(utcNow);

    public void SoftDelete(DateTimeOffset utcNow)
    {
        DeletedAt ??= utcNow;
    }
}
