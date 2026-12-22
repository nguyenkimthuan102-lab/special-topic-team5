using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Content.Contracts;
using BrainMemo.Content.Contracts.Events;
using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace BrainMemo.Discovery.Application.EventHandlers;

/// <summary>
/// Updates <c>published_chapter_count</c>, <c>first_published_at</c>, and <c>last_updated_at</c> on chapter publish.
/// Re-queries <see cref="IContentContract.CountPublishedChapters"/> so duplicate deliveries stay idempotent.
/// </summary>
internal sealed class ChapterPublishedEventHandler(
    IDiscoveryRepository repository,
    IContentContract contentContract,
    IClock clock,
    ILogger<ChapterPublishedEventHandler> logger) : IIntegrationEventHandler<ChapterPublished>
{
    public async Task HandleAsync(ChapterPublished @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        if (@event.CourseId == Guid.Empty)
        {
            return;
        }

        CourseEntry? entry = await repository.GetCourseEntryAsync(@event.CourseId, ct).ConfigureAwait(false);
        if (entry is null)
        {
            return;
        }

        int publishedCount = ResolvePublishedChapterCount(@event.CourseId, entry, @event.IsFirstPublish);
        entry.ApplyChapterPublished(publishedCount, @event.OccurredAt, clock.UtcNow);
        await repository.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private int ResolvePublishedChapterCount(Guid courseId, CourseEntry entry, bool isFirstPublish)
    {
        try
        {
            Result<int> result = contentContract.CountPublishedChapters(courseId);
            if (result.IsSuccess && result.Value >= 0)
            {
                return result.Value;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to query CountPublishedChapters for CourseId={CourseId}; falling back.", courseId);
        }

        return isFirstPublish ? (int)entry.PublishedChapterCount + 1 : Math.Max((int)entry.PublishedChapterCount, 1);
    }
}

/// <summary>
/// Updates <c>published_chapter_count</c> (and clears <c>first_published_at</c> if zero) when a published chapter is deleted.
/// </summary>
internal sealed class ChapterDeletedEventHandler(
    IDiscoveryRepository repository,
    IContentContract contentContract,
    IClock clock,
    ILogger<ChapterDeletedEventHandler> logger) : IIntegrationEventHandler<ChapterDeleted>
{
    public async Task HandleAsync(ChapterDeleted @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        if (@event.CourseId == Guid.Empty || !@event.WasPublished)
        {
            return;
        }

        CourseEntry? entry = await repository.GetCourseEntryAsync(@event.CourseId, ct).ConfigureAwait(false);
        if (entry is null)
        {
            return;
        }

        int remainingCount = ResolveRemainingPublishedCount(@event.CourseId, entry);
        entry.ApplyChapterDeleted(remainingCount, clock.UtcNow);
        await repository.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private int ResolveRemainingPublishedCount(Guid courseId, CourseEntry entry)
    {
        try
        {
            Result<int> result = contentContract.CountPublishedChapters(courseId);
            if (result.IsSuccess && result.Value >= 0)
            {
                return result.Value;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to query CountPublishedChapters for CourseId={CourseId}; falling back.", courseId);
        }

        return entry.PublishedChapterCount > 0 ? (int)entry.PublishedChapterCount - 1 : 0;
    }
}
