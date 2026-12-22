using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Course.Contracts.Events;
using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace BrainMemo.Discovery.Application.EventHandlers;

/// <summary>
/// Removes both <c>dsc_course_entry</c> and <c>dsc_course_activity_fact</c> on permanent deletion (§3.9.5.1).
/// </summary>
internal sealed class CoursePermanentlyDeletedEventHandler(
    IDiscoveryRepository repository,
    ILogger<CoursePermanentlyDeletedEventHandler> logger) : IIntegrationEventHandler<CoursePermanentlyDeleted>
{
    public async Task HandleAsync(CoursePermanentlyDeleted @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        if (@event.CourseId == Guid.Empty)
        {
            return;
        }

        CourseEntry? entry = await repository.GetCourseEntryAsync(@event.CourseId, ct).ConfigureAwait(false);
        if (entry is not null)
        {
            repository.RemoveCourseEntry(entry);
        }

        await repository.DeleteActivityFactsByCourseIdAsync(@event.CourseId, ct).ConfigureAwait(false);
        await repository.SaveChangesAsync(ct).ConfigureAwait(false);

        logger.LogInformation(
            "Purged Discovery read model and activity facts for permanently deleted CourseId={CourseId}.",
            @event.CourseId);
    }
}
