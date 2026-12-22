using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Application.EventHandlers;
using BrainMemo.Notification.Application.Options;
using BrainMemo.Notification.Domain.Entities;
using BrainMemo.SharedKernel.Time;
using Microsoft.Extensions.Options;

namespace BrainMemo.Notification.Application.Email;

/// <summary>
/// Processes due persistent <c>ACCOUNT_LOCKED</c> email deliveries from <c>ntf_email_delivery</c>.
/// </summary>
internal sealed class AccountLockedEmailRetryProcessor(
    IEmailDeliveryRepository repository,
    AccountLockedHandler accountLockedHandler,
    IClock clock,
    IOptions<NotificationOptions> options) : IAccountLockedEmailProcessor
{
    private readonly NotificationOptions _options = (options ?? throw new ArgumentNullException(nameof(options))).Value;

    public async Task<int> ProcessDueRetriesAsync(CancellationToken ct = default)
    {
        int batchSize = _options.GetNormalizedRetryWorkerBatchSize();
        IReadOnlyList<EmailDelivery> due = await repository
            .GetDuePendingAccountLockedAsync(clock.UtcNow, batchSize, ct)
            .ConfigureAwait(false);

        int processed = 0;
        foreach (EmailDelivery delivery in due)
        {
            ct.ThrowIfCancellationRequested();
            await accountLockedHandler
                .AttemptDeliveryAsync(delivery, fallbackLockType: null, fallbackUntil: null, ct)
                .ConfigureAwait(false);
            processed++;
        }

        return processed;
    }
}
