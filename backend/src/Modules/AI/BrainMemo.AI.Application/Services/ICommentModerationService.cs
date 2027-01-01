using BrainMemo.AI.Domain.Entities;
using BrainMemo.Learning.Contracts.Events;

namespace BrainMemo.AI.Application.Services;

public interface ICommentModerationService
{
    /// <summary>
    /// Moderates a newly created comment via PhoBERT, persists the scan log, and routes
    /// flagged content to Admin Moderation review without auto-hiding or deleting the comment.
    /// </summary>
    Task<AiModerationScanLog?> ModerateCommentCreatedAsync(
        CommentCreated @event,
        CancellationToken ct = default);

    /// <summary>
    /// Retries a single pending-retry or failed scan log safely and idempotently.
    /// </summary>
    Task<AiModerationScanLog?> RetryScanAsync(
        Guid scanLogId,
        bool isManualAdminRetry = false,
        CancellationToken ct = default);

    /// <summary>
    /// Processes a batch of due <c>PENDING_RETRY</c> scan logs.
    /// </summary>
    Task<int> ProcessDueRetriesAsync(CancellationToken ct = default);
}
