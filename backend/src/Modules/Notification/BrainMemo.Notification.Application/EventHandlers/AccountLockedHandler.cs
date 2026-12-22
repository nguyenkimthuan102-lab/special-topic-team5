using BrainMemo.BuildingBlocks.Abstractions.Email;
using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Identity.Contracts;
using BrainMemo.Identity.Contracts.Events;
using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Application.Email;
using BrainMemo.Notification.Application.Options;
using BrainMemo.Notification.Domain.Entities;
using BrainMemo.Notification.Domain.Enums;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BrainMemo.Notification.Application.EventHandlers;

/// <summary>
/// Handles Identity <see cref="AccountLocked"/> events by sending <c>ACCOUNT_LOCKED</c> email
/// and scheduling persistent DB-backed retries on transient SMTP failures (FR-NTF-01, FR-NTF-03).
/// </summary>
internal sealed class AccountLockedHandler(
    IEmailDeliveryRepository repository,
    IIdentityContract identityContract,
    IEmailTemplateRenderer templateRenderer,
    IEmailSender emailSender,
    IClock clock,
    IOptions<NotificationOptions> options,
    ILogger<AccountLockedHandler> logger)
    : IIntegrationEventHandler<AccountLocked>
{
    private readonly NotificationOptions _options = (options ?? throw new ArgumentNullException(nameof(options))).Value;

    public async Task HandleAsync(AccountLocked @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        if (@event.EventId == Guid.Empty || @event.UserId == Guid.Empty)
        {
            logger.LogWarning(
                "Skipping ACCOUNT_LOCKED email delivery due to invalid event payload (EventId={EventId}, UserId={UserId}).",
                @event.EventId,
                @event.UserId);
            return;
        }

        EmailDelivery? existing = await repository
            .FindBySourceEventAsync(@event.EventId, EmailTemplate.AccountLocked, ct)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            logger.LogDebug(
                "Deduplicated ACCOUNT_LOCKED email delivery for EventId={EventId} (existing Status={Status}).",
                @event.EventId,
                existing.Status.ToDatabaseValue());
            return;
        }

        EmailDelivery delivery = EmailDelivery.Create(
            UuidV7.NewGuid(),
            @event.EventId,
            EmailTemplate.AccountLocked,
            @event.UserId,
            clock.UtcNow);

        bool reserved = await repository.TryInsertAsync(delivery, ct).ConfigureAwait(false);
        if (!reserved)
        {
            logger.LogDebug(
                "Concurrent duplicate detected for ACCOUNT_LOCKED email delivery (EventId={EventId}); skipping send.",
                @event.EventId);
            return;
        }

        await AttemptDeliveryAsync(delivery, @event.Type, @event.Until, ct).ConfigureAwait(false);
    }

    internal async Task AttemptDeliveryAsync(
        EmailDelivery delivery,
        LockType? fallbackLockType,
        DateTimeOffset? fallbackUntil,
        CancellationToken ct)
    {
        int maxAttempts = _options.GetNormalizedPersistentMaxAttempts();
        int baseDelaySeconds = _options.GetNormalizedPersistentBaseDelaySeconds();

        try
        {
            Result<IReadOnlyList<UserSummaryDto>> summaryResult = await identityContract
                .GetUserSummary([delivery.RecipientUserId], ct)
                .ConfigureAwait(false);

            if (summaryResult.IsFailure || summaryResult.Value is null || summaryResult.Value.Count == 0 || string.IsNullOrWhiteSpace(summaryResult.Value[0].Email))
            {
                delivery.RecordAttemptFailed("Recipient email could not be resolved from Identity.", clock.UtcNow);
                await repository.UpdateAsync(delivery, ct).ConfigureAwait(false);
                logger.LogWarning(
                    "Failed ACCOUNT_LOCKED email delivery for EventId={EventId}, UserId={UserId}: recipient email unavailable.",
                    delivery.SourceEventId,
                    delivery.RecipientUserId);
                return;
            }

            string recipientEmail = summaryResult.Value[0].Email.Trim();

            LockType lockType = fallbackLockType ?? LockType.Temporary;
            DateTimeOffset? lockedUntil = fallbackUntil;
            string? lockReason = null;

            Result<AccountStatusDto> statusResult = await identityContract
                .GetAccountStatus(delivery.RecipientUserId, ct)
                .ConfigureAwait(false);
            if (statusResult.IsSuccess && statusResult.Value is not null)
            {
                if (string.Equals(statusResult.Value.Status, AccountStatuses.LockedPermanent, StringComparison.OrdinalIgnoreCase))
                {
                    lockType = LockType.Permanent;
                    lockedUntil = null;
                }
                else if (string.Equals(statusResult.Value.Status, AccountStatuses.LockedTemporary, StringComparison.OrdinalIgnoreCase))
                {
                    lockType = LockType.Temporary;
                    lockedUntil ??= statusResult.Value.LockedUntil;
                }

                lockReason = statusResult.Value.LockReason;
            }

            EmailMessage message = templateRenderer.RenderAccountLocked(
                recipientEmail,
                lockType,
                lockedUntil,
                lockReason);

            await emailSender.Send(message, ct).ConfigureAwait(false);
            delivery.RecordAttemptSent(clock.UtcNow);
            await repository.UpdateAsync(delivery, ct).ConfigureAwait(false);

            logger.LogInformation(
                "Delivered ACCOUNT_LOCKED email for EventId={EventId}, UserId={UserId} on attempt {Attempt}/{MaxAttempts}.",
                delivery.SourceEventId,
                delivery.RecipientUserId,
                delivery.AttemptCount,
                maxAttempts);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            string safeError = SensitiveDataSanitizer.BuildSafeErrorSummary(ex);
            bool transient = SmtpErrorClassifier.IsTransient(ex);
            int nextAttemptNumber = delivery.AttemptCount + 1;
            DateTimeOffset now = clock.UtcNow;

            if (transient && nextAttemptNumber < maxAttempts)
            {
                double factor = Math.Pow(2, Math.Min((int)delivery.AttemptCount, 10));
                TimeSpan backoff = TimeSpan.FromSeconds(Math.Min(baseDelaySeconds * factor, 3600));
                DateTimeOffset nextAttemptAt = now.Add(backoff);

                delivery.ScheduleRetry(safeError, now, nextAttemptAt);
                await repository.UpdateAsync(delivery, ct).ConfigureAwait(false);

                logger.LogWarning(
                    "Transient failure sending ACCOUNT_LOCKED email (EventId={EventId}, UserId={UserId}, Attempt={Attempt}/{MaxAttempts}); scheduled retry at {NextAttemptAt}: {SafeError}",
                    delivery.SourceEventId,
                    delivery.RecipientUserId,
                    delivery.AttemptCount,
                    maxAttempts,
                    nextAttemptAt,
                    safeError);
            }
            else
            {
                delivery.RecordAttemptFailed(safeError, now);
                await repository.UpdateAsync(delivery, ct).ConfigureAwait(false);

                logger.LogWarning(
                    "Terminal failure sending ACCOUNT_LOCKED email (EventId={EventId}, UserId={UserId}, Attempt={Attempt}/{MaxAttempts}, Transient={Transient}): {SafeError}",
                    delivery.SourceEventId,
                    delivery.RecipientUserId,
                    delivery.AttemptCount,
                    maxAttempts,
                    transient,
                    safeError);
            }
        }
    }
}
