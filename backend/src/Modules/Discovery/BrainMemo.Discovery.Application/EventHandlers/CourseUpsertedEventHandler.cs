using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Content.Contracts;
using BrainMemo.Course.Contracts.Events;
using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;
using BrainMemo.Profile.Contracts;
using BrainMemo.Profile.Contracts.Dtos;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace BrainMemo.Discovery.Application.EventHandlers;

/// <summary>
/// Synchronizes <c>dsc_course_entry</c> from Course <see cref="CourseUpserted"/> events.
/// Enforces revision ordering and guarantees ONLY_ME/hidden/deleted courses never remain in Discovery (D18, FR-DSC 3.6.1).
/// </summary>
internal sealed class CourseUpsertedEventHandler(
    IDiscoveryRepository repository,
    IProfileContract profileContract,
    IContentContract contentContract,
    IClock clock,
    ILogger<CourseUpsertedEventHandler> logger) : IIntegrationEventHandler<CourseUpserted>
{
    public async Task HandleAsync(CourseUpserted @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        if (@event.CourseId == Guid.Empty)
        {
            logger.LogWarning("Skipping CourseUpserted event with empty CourseId (EventId={EventId}).", @event.EventId);
            return;
        }

        CourseEntry? existing = await repository.GetCourseEntryAsync(@event.CourseId, ct).ConfigureAwait(false);
        DateTimeOffset now = clock.UtcNow;

        if (!@event.Eligible)
        {
            if (existing is null)
            {
                return;
            }

            if (!existing.ShouldDeleteForIneligibleRevision(@event.Revision))
            {
                logger.LogDebug(
                    "Ignoring stale ineligible CourseUpserted for CourseId={CourseId} (eventRev={EventRev} < currentRev={CurrentRev}).",
                    @event.CourseId,
                    @event.Revision,
                    existing.SourceRevision);
                return;
            }

            repository.RemoveCourseEntry(existing);
            await repository.SaveChangesAsync(ct).ConfigureAwait(false);
            return;
        }

        if (!DiscoveryEnumCodec.TryParseAccessMode(@event.AccessMode, out DiscoveryAccessMode accessMode)
            || !DiscoveryEnumCodec.TryParseCourseStatus(@event.Status, out DiscoveryCourseStatus courseStatus)
            || !@event.OwnerUserId.HasValue
            || @event.OwnerUserId.Value == Guid.Empty
            || string.IsNullOrWhiteSpace(@event.Name))
        {
            logger.LogWarning(
                "Received eligible CourseUpserted with invalid/ineligible metadata for CourseId={CourseId} (AccessMode={AccessMode}, Status={Status}); removing if present.",
                @event.CourseId,
                @event.AccessMode,
                @event.Status);

            if (existing is not null && existing.ShouldDeleteForIneligibleRevision(@event.Revision))
            {
                repository.RemoveCourseEntry(existing);
                await repository.SaveChangesAsync(ct).ConfigureAwait(false);
            }

            return;
        }

        string? ownerDisplayName = await ResolveOwnerDisplayNameAsync(@event.OwnerUserId.Value, ct).ConfigureAwait(false);

        if (existing is not null)
        {
            bool applied = existing.TryApplyUpsert(
                ownerUserId: @event.OwnerUserId.Value,
                ownerDisplayName: ownerDisplayName,
                name: @event.Name,
                description: @event.Description,
                coverStorageKey: null,
                accessMode: accessMode,
                courseStatus: courseStatus,
                tags: @event.Tags,
                revision: @event.Revision,
                occurredAt: @event.OccurredAt,
                syncedAt: now);

            if (!applied)
            {
                logger.LogDebug(
                    "Skipping stale/duplicate CourseUpserted for CourseId={CourseId} (eventRev={EventRev}, currentRev={CurrentRev}).",
                    @event.CourseId,
                    @event.Revision,
                    existing.SourceRevision);
                return;
            }

            await repository.SaveChangesAsync(ct).ConfigureAwait(false);
            return;
        }

        uint publishedChapters = ResolvePublishedChapterCount(@event.CourseId);
        CourseEntry created = CourseEntry.Create(
            courseId: @event.CourseId,
            ownerUserId: @event.OwnerUserId.Value,
            ownerDisplayName: ownerDisplayName ?? "Người dùng",
            name: @event.Name,
            description: @event.Description,
            coverStorageKey: null,
            accessMode: accessMode,
            courseStatus: courseStatus,
            tags: @event.Tags,
            sourceRevision: @event.Revision,
            lastUpdatedAt: @event.OccurredAt,
            syncedAt: now,
            publishedChapterCount: publishedChapters,
            firstPublishedAt: publishedChapters > 0 ? @event.OccurredAt : null);

        await repository.AddCourseEntryAsync(created, ct).ConfigureAwait(false);
        await repository.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private async Task<string?> ResolveOwnerDisplayNameAsync(Guid ownerUserId, CancellationToken ct)
    {
        try
        {
            Result<IReadOnlyList<DisplayInfoDto>> result = await profileContract
                .GetDisplayInfo([ownerUserId], ct)
                .ConfigureAwait(false);

            if (result.IsSuccess && result.Value.Count > 0 && !string.IsNullOrWhiteSpace(result.Value[0].DisplayName))
            {
                return result.Value[0].DisplayName;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to resolve display name for OwnerUserId={OwnerUserId}; falling back.", ownerUserId);
        }

        return null;
    }

    private uint ResolvePublishedChapterCount(Guid courseId)
    {
        try
        {
            Result<int> result = contentContract.CountPublishedChapters(courseId);
            if (result.IsSuccess && result.Value > 0)
            {
                return (uint)result.Value;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read published chapter count for CourseId={CourseId}; defaulting to 0.", courseId);
        }

        return 0;
    }
}
