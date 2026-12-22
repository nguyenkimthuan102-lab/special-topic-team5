using BrainMemo.Notification.Domain.Enums;
using BrainMemo.SharedKernel.Domain;

namespace BrainMemo.Notification.Domain.Entities;

/// <summary>
/// System-wide broadcast announcement entity mapped to <c>ntf_announcement</c>.
/// </summary>
public sealed class Announcement : AggregateRoot<Guid>
{
    public const int MaxTitleLength = 200;

    private Announcement()
    {
    }

    private Announcement(
        Guid id,
        string title,
        string body,
        Guid createdByUserId,
        DateTimeOffset createdAt)
        : base(id)
    {
        Title = title;
        Body = body;
        CreatedByUserId = createdByUserId;
        DispatchStatus = AnnouncementDispatchStatus.Pending;
        CreatedAt = createdAt;
    }

    public string Title { get; private set; } = string.Empty;

    public string Body { get; private set; } = string.Empty;

    public Guid CreatedByUserId { get; private set; }

    public AnnouncementDispatchStatus DispatchStatus { get; private set; }

    public int? RecipientCount { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? DispatchedAt { get; private set; }

    public static Announcement Create(
        Guid id,
        string title,
        string body,
        Guid createdByUserId,
        DateTimeOffset utcNow)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Announcement id cannot be empty.", nameof(id));
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("Announcement title cannot be empty.", nameof(title));
        }

        string trimmedTitle = title.Trim();
        if (trimmedTitle.Length > MaxTitleLength)
        {
            throw new ArgumentException($"Announcement title cannot exceed {MaxTitleLength} characters.", nameof(title));
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            throw new ArgumentException("Announcement body cannot be empty.", nameof(body));
        }

        if (createdByUserId == Guid.Empty)
        {
            throw new ArgumentException("Creator user id cannot be empty.", nameof(createdByUserId));
        }

        return new Announcement(id, trimmedTitle, body.Trim(), createdByUserId, utcNow);
    }

    public void MarkCompleted(int recipientCount, DateTimeOffset utcNow)
    {
        if (recipientCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(recipientCount), "Recipient count cannot be negative.");
        }

        DispatchStatus = AnnouncementDispatchStatus.Completed;
        RecipientCount = recipientCount;
        DispatchedAt = utcNow;
    }
}
