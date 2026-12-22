using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;

namespace BrainMemo.Discovery.Application.Abstractions;

public sealed record DiscoverySearchCriteria(
    string? Query,
    string? Tag,
    DiscoveryAccessMode? AccessMode,
    DiscoveryCourseStatus? Status,
    DiscoverySortOption Sort,
    int Page,
    int PageSize);

public sealed record Top10CourseCount(
    CourseEntry Course,
    int Count);

public interface IDiscoveryRepository
{
    Task<CourseEntry?> GetCourseEntryAsync(Guid courseId, CancellationToken ct = default);

    Task<IReadOnlyList<CourseEntry>> GetCourseEntriesByIdsAsync(
        IReadOnlyList<Guid> courseIds,
        CancellationToken ct = default);

    Task<IReadOnlyList<CourseEntry>> GetCourseEntriesByOwnerAsync(
        Guid ownerUserId,
        CancellationToken ct = default);

    Task<IReadOnlyList<CourseEntry>> ListAllCourseEntriesAsync(CancellationToken ct = default);

    Task AddCourseEntryAsync(CourseEntry entry, CancellationToken ct = default);

    void RemoveCourseEntry(CourseEntry entry);

    /// <summary>
    /// Inserts an activity fact idempotently by <c>source_event_id</c>.
    /// Returns false when the fact was already recorded (duplicate event).
    /// </summary>
    Task<bool> TryInsertActivityFactAsync(CourseActivityFact fact, CancellationToken ct = default);

    Task DeleteActivityFactsByCourseIdAsync(Guid courseId, CancellationToken ct = default);

    Task<IReadOnlyList<CourseEntry>> ListRecentlyUpdatedAsync(int limit, CancellationToken ct = default);

    Task<IReadOnlyList<CourseEntry>> ListRandomRecommendedAsync(int limit, CancellationToken ct = default);

    Task<(IReadOnlyList<CourseEntry> Items, long TotalItems)> SearchCoursesAsync(
        DiscoverySearchCriteria criteria,
        CancellationToken ct = default);

    Task<IReadOnlyList<Top10CourseCount>> GetTop10Async(
        DiscoveryTop10Metric metric,
        DiscoveryTop10Window window,
        DateTimeOffset utcNow,
        int limit,
        CancellationToken ct = default);

    Task AddSearchHistoryAsync(SearchHistoryEntry entry, CancellationToken ct = default);

    Task<IReadOnlyList<SearchHistoryEntry>> ListSearchHistoryAsync(
        Guid userId,
        int limit,
        CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
