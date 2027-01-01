using BrainMemo.AI.Application.Services;
using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Learning.Contracts.Events;
using Microsoft.Extensions.Logging;

namespace BrainMemo.AI.Application.EventHandlers;

/// <summary>
/// Subscribes to <see cref="CommentCreated"/> integration events and triggers PhoBERT AI moderation.
/// Never propagates failures back to comment creation so user comments are never lost when AI is degraded.
/// </summary>
public sealed class CommentCreatedModerationEventHandler(
    ICommentModerationService commentModerationService,
    ILogger<CommentCreatedModerationEventHandler> logger) : IIntegrationEventHandler<CommentCreated>
{
    public async Task HandleAsync(CommentCreated @event, CancellationToken ct = default)
    {
        try
        {
            await commentModerationService
                .ModerateCommentCreatedAsync(@event, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Unexpected failure handling CommentCreated moderation for event {EventId}, comment {CommentId}. Suppressed to preserve user comment.",
                @event.EventId,
                @event.CommentId);
        }
    }
}
