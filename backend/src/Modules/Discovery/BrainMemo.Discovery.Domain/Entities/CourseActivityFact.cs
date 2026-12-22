using BrainMemo.Discovery.Domain.Enums;

namespace BrainMemo.Discovery.Domain.Entities;

/// <summary>
/// Append-only time-series fact (<c>dsc_course_activity_fact</c>) powering windowed Top 10 rankings (FR-DSC-10).
/// Deduplicated strictly by <see cref="SourceEventId"/> via unique index <c>uk_dsc_fact_source_event</c>.
/// </summary>
public sealed class CourseActivityFact
{
    private CourseActivityFact()
    {
    }

    public Guid Id { get; private set; }
    public Guid CourseId { get; private set; }
    public CourseActivityType ActivityType { get; private set; }
    public Guid? UserId { get; private set; }
    public Guid SourceEventId { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

    public static CourseActivityFact Create(
        Guid id,
        Guid courseId,
        CourseActivityType activityType,
        Guid? userId,
        Guid sourceEventId,
        DateTimeOffset occurredAt)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Fact Id cannot be empty.", nameof(id));
        }

        if (courseId == Guid.Empty)
        {
            throw new ArgumentException("CourseId cannot be empty.", nameof(courseId));
        }

        if (sourceEventId == Guid.Empty)
        {
            throw new ArgumentException("SourceEventId cannot be empty.", nameof(sourceEventId));
        }

        return new CourseActivityFact
        {
            Id = id,
            CourseId = courseId,
            ActivityType = activityType,
            UserId = userId == Guid.Empty ? null : userId,
            SourceEventId = sourceEventId,
            OccurredAt = occurredAt,
        };
    }
}
