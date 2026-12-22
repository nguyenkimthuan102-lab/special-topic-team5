using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Profile.Contracts.Events;
using BrainMemo.SharedKernel.Time;

namespace BrainMemo.Discovery.Application.EventHandlers;

/// <summary>
/// Refreshes <c>owner_display_name</c> across all Discovery entries owned by the updated user (FR-DSC-04).
/// </summary>
internal sealed class ProfileUpdatedEventHandler(
    IDiscoveryRepository repository,
    IClock clock) : IIntegrationEventHandler<ProfileUpdated>
{
    public async Task HandleAsync(ProfileUpdated @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        if (@event.UserId == Guid.Empty || string.IsNullOrWhiteSpace(@event.DisplayName))
        {
            return;
        }

        IReadOnlyList<CourseEntry> ownedEntries = await repository
            .GetCourseEntriesByOwnerAsync(@event.UserId, ct)
            .ConfigureAwait(false);

        if (ownedEntries.Count == 0)
        {
            return;
        }

        DateTimeOffset now = clock.UtcNow;
        foreach (CourseEntry entry in ownedEntries)
        {
            entry.UpdateOwnerDisplayName(@event.DisplayName, now);
        }

        await repository.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
