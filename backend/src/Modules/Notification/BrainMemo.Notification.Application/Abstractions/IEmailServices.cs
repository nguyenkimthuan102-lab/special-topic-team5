using BrainMemo.BuildingBlocks.Abstractions.Email;
using BrainMemo.Identity.Contracts;

namespace BrainMemo.Notification.Application.Abstractions;

/// <summary>
/// Builds localized Vietnamese HTML and plain-text transactional email messages for the 3 FR-NTF-03 templates.
/// </summary>
public interface IEmailTemplateRenderer
{
    EmailMessage RenderVerifyEmail(string toEmail, string rawToken);

    EmailMessage RenderResetPassword(string toEmail, string rawToken);

    EmailMessage RenderAccountLocked(
        string toEmail,
        LockType lockType,
        DateTimeOffset? lockedUntil,
        string? lockReason);
}

/// <summary>
/// Injectable delay abstraction enabling deterministic unit testing of in-memory email retries.
/// </summary>
public interface IEmailRetryDelay
{
    Task DelayAsync(TimeSpan delay, CancellationToken ct = default);
}

/// <summary>
/// Processes persistent DB-backed retries for due <c>ACCOUNT_LOCKED</c> email deliveries.
/// </summary>
public interface IAccountLockedEmailProcessor
{
    Task<int> ProcessDueRetriesAsync(CancellationToken ct = default);
}
