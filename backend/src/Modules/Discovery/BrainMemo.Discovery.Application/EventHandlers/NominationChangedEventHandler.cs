using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Course.Contracts.Events;
using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;
using BrainMemo.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace BrainMemo.Discovery.Application.EventHandlers;

/// <summary>
/// Updates <c>nomination_count</c> and records idempotent <c>NOMINATION_NEW</c>/<c>NOMINATION_WITHDRAWN</c> facts (N64).
/// </summary>
internal sealed class NominationChangedEventHandler(
    IDiscoveryRepository repository,
    IClock clock,
    ILogger<NominationChangedEventHandler> logger) : IIntegrationEventHandler<NominationChanged>
{
    public async Task HandleAsync(NominationChanged @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        if (@event.EventId == Guid.Empty || @event.CourseId == Guid.Empty)
        {
            return;
        }

        CourseActivityFact fact = CourseActivityFact.Create(
            id: UuidV7.NewGuid(),
            courseId: @event.CourseId,
            activityType: @event.IsActive
                ? CourseActivityType.NominationNew
                : CourseActivityType.NominationWithdrawn,
            userId: @event.UserId,
            sourceEventId: @event.EventId,
            occurredAt: @event.OccurredAt);

        bool inserted = await repository.TryInsertActivityFactAsync(fact, ct).ConfigureAwait(false);
        if (!inserted)
        {
            logger.LogDebug("Deduplicated NominationChanged event {EventId} for CourseId={CourseId}.", @event.EventId, @event.CourseId);
            return;
        }

        CourseEntry? entry = await repository.GetCourseEntryAsync(@event.CourseId, ct).ConfigureAwait(false);
        if (entry is null)
        {
            return;
        }

        if (@event.IsActive)
        {
            entry.IncrementNominationCount(clock.UtcNow);
        }
        else
        {
            entry.DecrementNominationCount(clock.UtcNow);
        }

        await repository.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
