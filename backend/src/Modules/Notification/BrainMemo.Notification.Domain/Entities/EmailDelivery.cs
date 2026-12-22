using BrainMemo.Notification.Domain.Enums;
using BrainMemo.SharedKernel.Domain;

namespace BrainMemo.Notification.Domain.Entities;

/// <summary>
/// Tracks transactional email deliveries mapped to <c>ntf_email_delivery</c>.
/// Never stores raw tokens, verification/reset links, or credentials (NFR-04).
/// </summary>
public sealed class EmailDelivery : AggregateRoot<Guid>
{
    public const int MaxLastErrorLength = 500;
    public const byte MaxAttemptByte = 127;

    private EmailDelivery()
    {
    }

    private EmailDelivery(
        Guid id,
        Guid sourceEventId,
        EmailTemplate template,
        Guid recipientUserId,
        DateTimeOffset createdAt)
        : base(id)
    {
        SourceEventId = sourceEventId;
        Template = template;
        RecipientUserId = recipientUserId;
        Status = EmailDeliveryStatus.Pending;
        AttemptCount = 0;
        CreatedAt = createdAt;
    }

    public Guid SourceEventId { get; private set; }

    public EmailTemplate Template { get; private set; }

    public Guid RecipientUserId { get; private set; }

    public EmailDeliveryStatus Status { get; private set; }

    public byte AttemptCount { get; private set; }

    public DateTimeOffset? NextAttemptAt { get; private set; }

    public DateTimeOffset? LastAttemptAt { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static EmailDelivery Create(
        Guid id,
        Guid sourceEventId,
        EmailTemplate template,
        Guid recipientUserId,
        DateTimeOffset utcNow)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Email delivery id cannot be empty.", nameof(id));
        }

        if (sourceEventId == Guid.Empty)
        {
            throw new ArgumentException("Source event id cannot be empty.", nameof(sourceEventId));
        }

        if (recipientUserId == Guid.Empty)
        {
            throw new ArgumentException("Recipient user id cannot be empty.", nameof(recipientUserId));
        }

        return new EmailDelivery(id, sourceEventId, template, recipientUserId, utcNow);
    }

    public void MarkSent(int totalAttempts, DateTimeOffset utcNow)
    {
        if (totalAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(totalAttempts), "Total attempts must be at least 1.");
        }

        AttemptCount = ClampAttempts(totalAttempts);
        Status = EmailDeliveryStatus.Sent;
        LastAttemptAt = utcNow;
        SentAt = utcNow;
        NextAttemptAt = null;
        LastError = null;
    }

    public void RecordAttemptSent(DateTimeOffset utcNow)
    {
        AttemptCount = ClampAttempts(AttemptCount + 1);
        Status = EmailDeliveryStatus.Sent;
        LastAttemptAt = utcNow;
        SentAt = utcNow;
        NextAttemptAt = null;
        LastError = null;
    }

    public void ScheduleRetry(string safeErrorSummary, DateTimeOffset utcNow, DateTimeOffset nextAttemptAt)
    {
        if (Template.ContainsSensitiveToken())
        {
            throw new InvalidOperationException(
                $"Template '{Template.ToDatabaseValue()}' contains a sensitive token and cannot schedule persistent DB retries (ck_ntf_email_token_templates).");
        }

        if (nextAttemptAt < utcNow)
        {
            throw new ArgumentOutOfRangeException(nameof(nextAttemptAt), "Next attempt time cannot be earlier than current attempt time.");
        }

        AttemptCount = ClampAttempts(AttemptCount + 1);
        Status = EmailDeliveryStatus.Pending;
        LastAttemptAt = utcNow;
        NextAttemptAt = nextAttemptAt;
        SentAt = null;
        LastError = NormalizeSafeError(safeErrorSummary);
    }

    public void MarkFailed(int totalAttempts, string safeErrorSummary, DateTimeOffset utcNow)
    {
        if (totalAttempts < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(totalAttempts), "Total attempts cannot be negative.");
        }

        AttemptCount = ClampAttempts(totalAttempts);
        Status = EmailDeliveryStatus.Failed;
        LastAttemptAt = utcNow;
        NextAttemptAt = null;
        SentAt = null;
        LastError = NormalizeSafeError(safeErrorSummary);
    }

    public void RecordAttemptFailed(string safeErrorSummary, DateTimeOffset utcNow)
    {
        AttemptCount = ClampAttempts(AttemptCount + 1);
        Status = EmailDeliveryStatus.Failed;
        LastAttemptAt = utcNow;
        NextAttemptAt = null;
        SentAt = null;
        LastError = NormalizeSafeError(safeErrorSummary);
    }

    private static byte ClampAttempts(int attempts) =>
        (byte)Math.Clamp(attempts, 0, MaxAttemptByte);

    private static string NormalizeSafeError(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            return "Email delivery failed.";
        }

        string normalized = error.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return normalized.Length <= MaxLastErrorLength
            ? normalized
            : normalized[..MaxLastErrorLength];
    }
}
