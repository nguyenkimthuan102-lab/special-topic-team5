using BrainMemo.Notification.Domain.Entities;
using BrainMemo.Notification.Domain.Enums;

namespace BrainMemo.Notification.Application.Abstractions;

/// <summary>
/// Persistence abstraction for <c>ntf_email_delivery</c> idempotency and retry tracking.
/// </summary>
public interface IEmailDeliveryRepository
{
    Task<EmailDelivery?> FindBySourceEventAsync(
        Guid sourceEventId,
        EmailTemplate template,
        CancellationToken ct = default);

    /// <summary>
    /// Attempts to insert a new delivery record. Returns <c>false</c> if a concurrent insert violated
    /// <c>uk_ntf_email_event_template (source_event_id, template)</c>.
    /// </summary>
    Task<bool> TryInsertAsync(EmailDelivery delivery, CancellationToken ct = default);

    Task UpdateAsync(EmailDelivery delivery, CancellationToken ct = default);

    Task<IReadOnlyList<EmailDelivery>> GetDuePendingAccountLockedAsync(
        DateTimeOffset utcNow,
        int batchSize,
        CancellationToken ct = default);
}
