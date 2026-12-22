using BrainMemo.BuildingBlocks.Abstractions.Email;
using BrainMemo.Identity.Contracts;
using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Application.Options;
using BrainMemo.Notification.Domain.Entities;
using BrainMemo.Notification.Domain.Enums;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BrainMemo.Notification.Application.Email;

/// <summary>
/// Coordinates idempotent delivery, in-memory retry, and safe persistence for token-bearing emails
/// (<c>VERIFY_EMAIL</c> and <c>RESET_PASSWORD</c>). Raw tokens never touch the database or logs (NFR-04).
/// </summary>
internal sealed class TokenEmailDeliveryCoordinator(
    IEmailDeliveryRepository repository,
    IIdentityContract identityContract,
    IEmailSender emailSender,
    IEmailRetryDelay retryDelay,
    IClock clock,
    IOptions<NotificationOptions> options,
    ILogger<TokenEmailDeliveryCoordinator> logger)
{
    private readonly NotificationOptions _options = (options ?? throw new ArgumentNullException(nameof(options))).Value;

    public async Task DeliverAsync(
        Guid sourceEventId,
        Guid recipientUserId,
        EmailTemplate template,
        string rawToken,
        Func<string, string, EmailMessage> renderMessage,
        CancellationToken ct)
    {
        if (!template.ContainsSensitiveToken())
        {
            throw new ArgumentException($"Template '{template}' is not a token-bearing email template.", nameof(template));
        }

        if (sourceEventId == Guid.Empty || recipientUserId == Guid.Empty || string.IsNullOrWhiteSpace(rawToken))
        {
            logger.LogWarning(
                "Skipping {Template} email delivery due to invalid event payload (EventId={EventId}, UserId={UserId}, HasToken={HasToken}).",
                template.ToDatabaseValue(),
                sourceEventId,
                recipientUserId,
                !string.IsNullOrWhiteSpace(rawToken));
            return;
        }

        EmailDelivery? existing = await repository
            .FindBySourceEventAsync(sourceEventId, template, ct)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            logger.LogDebug(
                "Deduplicated {Template} email delivery for EventId={EventId} (existing Status={Status}).",
                template.ToDatabaseValue(),
                sourceEventId,
                existing.Status.ToDatabaseValue());
            return;
        }

        EmailDelivery delivery = EmailDelivery.Create(
            UuidV7.NewGuid(),
            sourceEventId,
            template,
            recipientUserId,
            clock.UtcNow);

        bool reserved = await repository.TryInsertAsync(delivery, ct).ConfigureAwait(false);
        if (!reserved)
        {
            logger.LogDebug(
                "Concurrent duplicate detected for {Template} email delivery (EventId={EventId}); skipping send.",
                template.ToDatabaseValue(),
                sourceEventId);
            return;
        }

        try
        {
            string? recipientEmail = await ResolveRecipientEmailAsync(recipientUserId, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(recipientEmail))
            {
                delivery.MarkFailed(0, "Recipient email could not be resolved from Identity.", clock.UtcNow);
                await repository.UpdateAsync(delivery, ct).ConfigureAwait(false);
                logger.LogWarning(
                    "Failed {Template} email delivery for EventId={EventId}, UserId={UserId}: recipient email unavailable.",
                    template.ToDatabaseValue(),
                    sourceEventId,
                    recipientUserId);
                return;
            }

            EmailMessage message = renderMessage(recipientEmail, rawToken);
            int maxAttempts = _options.GetNormalizedInMemoryMaxAttempts();
            int baseDelayMs = _options.GetNormalizedInMemoryBaseDelayMs();
            string lastSafeError = "Email delivery failed.";

            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    await emailSender.Send(message, ct).ConfigureAwait(false);
                    delivery.MarkSent(attempt, clock.UtcNow);
                    await repository.UpdateAsync(delivery, ct).ConfigureAwait(false);

                    logger.LogInformation(
                        "Delivered {Template} email for EventId={EventId}, UserId={UserId} on attempt {Attempt}/{MaxAttempts}.",
                        template.ToDatabaseValue(),
                        sourceEventId,
                        recipientUserId,
                        attempt,
                        maxAttempts);
                    return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastSafeError = SensitiveDataSanitizer.BuildSafeErrorSummary(ex, rawToken);
                    bool transient = SmtpErrorClassifier.IsTransient(ex);

                    logger.LogWarning(
                        "Attempt {Attempt}/{MaxAttempts} failed for {Template} email (EventId={EventId}, UserId={UserId}, Transient={Transient}): {SafeError}",
                        attempt,
                        maxAttempts,
                        template.ToDatabaseValue(),
                        sourceEventId,
                        recipientUserId,
                        transient,
                        lastSafeError);

                    if (!transient || attempt >= maxAttempts)
                    {
                        delivery.MarkFailed(attempt, lastSafeError, clock.UtcNow);
                        await repository.UpdateAsync(delivery, ct).ConfigureAwait(false);
                        return;
                    }

                    if (baseDelayMs > 0)
                    {
                        double factor = Math.Pow(2, attempt - 1);
                        TimeSpan delay = TimeSpan.FromMilliseconds(Math.Min(baseDelayMs * factor, 30_000));
                        await retryDelay.DelayAsync(delay, ct).ConfigureAwait(false);
                    }
                }
            }

            delivery.MarkFailed(maxAttempts, lastSafeError, clock.UtcNow);
            await repository.UpdateAsync(delivery, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            string safeError = SensitiveDataSanitizer.BuildSafeErrorSummary(ex, rawToken);
            logger.LogError(
                "Unexpected error during {Template} email delivery (EventId={EventId}, UserId={UserId}): {SafeError}",
                template.ToDatabaseValue(),
                sourceEventId,
                recipientUserId,
                safeError);

            try
            {
                delivery.MarkFailed(delivery.AttemptCount, safeError, clock.UtcNow);
                await repository.UpdateAsync(delivery, ct).ConfigureAwait(false);
            }
            catch (Exception persistEx)
            {
                logger.LogError(
                    "Failed to persist FAILED status for {Template} email delivery (EventId={EventId}): {SafeError}",
                    template.ToDatabaseValue(),
                    sourceEventId,
                    SensitiveDataSanitizer.BuildSafeErrorSummary(persistEx, rawToken));
            }
        }
    }

    private async Task<string?> ResolveRecipientEmailAsync(Guid userId, CancellationToken ct)
    {
        Result<IReadOnlyList<UserSummaryDto>> summaryResult = await identityContract
            .GetUserSummary([userId], ct)
            .ConfigureAwait(false);

        if (summaryResult.IsFailure || summaryResult.Value is null || summaryResult.Value.Count == 0)
        {
            return null;
        }

        string email = summaryResult.Value[0].Email;
        return string.IsNullOrWhiteSpace(email) ? null : email.Trim();
    }
}
