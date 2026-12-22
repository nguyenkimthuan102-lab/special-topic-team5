using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Course.Contracts.Events;
using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;
using BrainMemo.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace BrainMemo.Discovery.Application.EventHandlers;

/// <summary>
/// Updates <c>learner_count</c> and records idempotent <c>ENROLLMENT_NEW</c> facts for Top 10 rankings.
/// </summary>
internal sealed class EnrollmentChangedEventHandler(
    IDiscoveryRepository repository,
    IClock clock,
    ILogger<EnrollmentChangedEventHandler> logger) : IIntegrationEventHandler<EnrollmentChanged>
{
    private const string ActiveStatus = "ACTIVE";

    public async Task HandleAsync(EnrollmentChanged @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        if (@event.EventId == Guid.Empty || @event.CourseId == Guid.Empty)
        {
            return;
        }

        string? fromStatus = !string.IsNullOrWhiteSpace(@event.FromStatus)
            ? @event.FromStatus.Trim().ToUpperInvariant()
            : @event.PreviousStatus?.Trim().ToUpperInvariant();

        string? toStatus = !string.IsNullOrWhiteSpace(@event.ToStatus)
            ? @event.ToStatus.Trim().ToUpperInvariant()
            : @event.NewStatus?.Trim().ToUpperInvariant();

        bool becameActive = string.Equals(toStatus, ActiveStatus, StringComparison.Ordinal)
            && !string.Equals(fromStatus, ActiveStatus, StringComparison.Ordinal);

        bool leftActive = string.Equals(fromStatus, ActiveStatus, StringComparison.Ordinal)
            && !string.Equals(toStatus, ActiveStatus, StringComparison.Ordinal);

        if (!becameActive && !leftActive)
        {
            return;
        }

        DateTimeOffset now = clock.UtcNow;

        if (becameActive)
        {
            CourseActivityFact fact = CourseActivityFact.Create(
                id: UuidV7.NewGuid(),
                courseId: @event.CourseId,
                activityType: CourseActivityType.EnrollmentNew,
                userId: @event.UserId,
                sourceEventId: @event.EventId,
                occurredAt: @event.OccurredAt);

            bool inserted = await repository.TryInsertActivityFactAsync(fact, ct).ConfigureAwait(false);
            if (!inserted)
            {
                logger.LogDebug("Deduplicated EnrollmentChanged event {EventId} for CourseId={CourseId}.", @event.EventId, @event.CourseId);
                return;
            }

            CourseEntry? entry = await repository.GetCourseEntryAsync(@event.CourseId, ct).ConfigureAwait(false);
            if (entry is not null)
            {
                entry.IncrementLearnerCount(now);
                await repository.SaveChangesAsync(ct).ConfigureAwait(false);
            }

            return;
        }

        // Transitioned out of ACTIVE (LEFT or REMOVED)
        CourseEntry? existing = await repository.GetCourseEntryAsync(@event.CourseId, ct).ConfigureAwait(false);
        if (existing is not null)
        {
            existing.DecrementLearnerCount(now);
            await repository.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }
}
