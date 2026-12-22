using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace BrainMemo.Discovery.Infrastructure.Persistence;

internal sealed class DiscoveryRepository(DiscoveryDbContext dbContext) : IDiscoveryRepository
{
    public async Task<CourseEntry?> GetCourseEntryAsync(Guid courseId, CancellationToken ct = default)
    {
        return await dbContext.CourseEntries
            .FirstOrDefaultAsync(e => e.CourseId == courseId, ct)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CourseEntry>> GetCourseEntriesByIdsAsync(
        IReadOnlyList<Guid> courseIds,
        CancellationToken ct = default)
    {
        if (courseIds.Count == 0)
        {
            return [];
        }

        Guid[] distinct = courseIds.Distinct().ToArray();
        return await dbContext.CourseEntries
            .AsNoTracking()
            .Where(e => distinct.Contains(e.CourseId))
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CourseEntry>> GetCourseEntriesByOwnerAsync(
        Guid ownerUserId,
        CancellationToken ct = default)
    {
        return await dbContext.CourseEntries
            .Where(e => e.OwnerUserId == ownerUserId)
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CourseEntry>> ListAllCourseEntriesAsync(CancellationToken ct = default)
    {
        return await dbContext.CourseEntries
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task AddCourseEntryAsync(CourseEntry entry, CancellationToken ct = default)
    {
        await dbContext.CourseEntries.AddAsync(entry, ct).ConfigureAwait(false);
    }

    public void RemoveCourseEntry(CourseEntry entry)
    {
        dbContext.CourseEntries.Remove(entry);
    }

    public async Task<bool> TryInsertActivityFactAsync(CourseActivityFact fact, CancellationToken ct = default)
    {
        bool exists = await dbContext.CourseActivityFacts
            .AsNoTracking()
            .AnyAsync(f => f.SourceEventId == fact.SourceEventId, ct)
            .ConfigureAwait(false);

        if (exists)
        {
            return false;
        }

        await dbContext.CourseActivityFacts.AddAsync(fact, ct).ConfigureAwait(false);
        try
        {
            await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException ex) when (IsDuplicateKeyException(ex))
        {
            dbContext.Entry(fact).State = EntityState.Detached;
            return false;
        }
    }

    public async Task DeleteActivityFactsByCourseIdAsync(Guid courseId, CancellationToken ct = default)
    {
        List<CourseActivityFact> facts = await dbContext.CourseActivityFacts
            .Where(f => f.CourseId == courseId)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (facts.Count > 0)
        {
            dbContext.CourseActivityFacts.RemoveRange(facts);
        }
    }

    public async Task<IReadOnlyList<CourseEntry>> ListRecentlyUpdatedAsync(int limit, CancellationToken ct = default)
    {
        int take = Math.Clamp(limit, 1, 50);
        return await dbContext.CourseEntries
            .AsNoTracking()
            .OrderByDescending(e => e.LastUpdatedAt)
            .ThenBy(e => e.CourseId)
            .Take(take)
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CourseEntry>> ListRandomRecommendedAsync(int limit, CancellationToken ct = default)
    {
        int take = Math.Clamp(limit, 1, 50);

        List<Guid> allIds = await dbContext.CourseEntries
            .AsNoTracking()
            .Select(e => e.CourseId)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (allIds.Count == 0)
        {
            return [];
        }

        // Independent Fisher-Yates shuffle on every page load (FR-DSC-02).
        for (int i = allIds.Count - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (allIds[i], allIds[j]) = (allIds[j], allIds[i]);
        }

        Guid[] chosenIds = allIds.Take(take).ToArray();
        List<CourseEntry> loaded = await dbContext.CourseEntries
            .AsNoTracking()
            .Where(e => chosenIds.Contains(e.CourseId))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        Dictionary<Guid, CourseEntry> map = loaded.ToDictionary(static e => e.CourseId);
        List<CourseEntry> ordered = new(chosenIds.Length);
        foreach (Guid id in chosenIds)
        {
            if (map.TryGetValue(id, out CourseEntry? entry))
            {
                ordered.Add(entry);
            }
        }

        return ordered;
    }

    public async Task<(IReadOnlyList<CourseEntry> Items, long TotalItems)> SearchCoursesAsync(
        DiscoverySearchCriteria criteria,
        CancellationToken ct = default)
    {
        IQueryable<CourseEntry> query = dbContext.CourseEntries.AsNoTracking();

        if (criteria.AccessMode.HasValue)
        {
            DiscoveryAccessMode accessMode = criteria.AccessMode.Value;
            query = query.Where(e => e.AccessMode == accessMode);
        }

        if (criteria.Status.HasValue)
        {
            DiscoveryCourseStatus status = criteria.Status.Value;
            query = query.Where(e => e.CourseStatus == status);
        }

        if (!string.IsNullOrWhiteSpace(criteria.Query))
        {
            string pattern = criteria.Query.Trim().ToLowerInvariant();
            query = query.Where(e =>
                e.Name.ToLower().Contains(pattern)
                || e.OwnerDisplayName.ToLower().Contains(pattern));
        }

        if (criteria.Sort == DiscoverySortOption.NewestLaunch)
        {
            query = query.Where(e => e.PublishedChapterCount > 0 && e.FirstPublishedAt != null);
        }

        IOrderedQueryable<CourseEntry> ordered = ApplySort(query, criteria.Sort);

        if (string.IsNullOrWhiteSpace(criteria.Tag))
        {
            long total = await ordered.LongCountAsync(ct).ConfigureAwait(false);
            if (total == 0)
            {
                return ([], 0);
            }

            List<CourseEntry> pageItems = await ordered
                .Skip((criteria.Page - 1) * criteria.PageSize)
                .Take(criteria.PageSize)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            return (pageItems, total);
        }

        // Exact case-insensitive tag match over JSON array (provider-agnostic across MySQL 8 and EF InMemory).
        string targetTag = criteria.Tag.Trim();
        List<CourseEntry> candidates = await ordered
            .Where(e => e.TagListJson != null)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        List<CourseEntry> matched = candidates
            .Where(e => e.GetTags().Any(t => string.Equals(t, targetTag, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        long matchedTotal = matched.Count;
        List<CourseEntry> sliced = matched
            .Skip((criteria.Page - 1) * criteria.PageSize)
            .Take(criteria.PageSize)
            .ToList();

        return (sliced, matchedTotal);
    }

    public async Task<IReadOnlyList<Top10CourseCount>> GetTop10Async(
        DiscoveryTop10Metric metric,
        DiscoveryTop10Window window,
        DateTimeOffset utcNow,
        int limit,
        CancellationToken ct = default)
    {
        int take = Math.Clamp(limit, 1, 50);

        if (window == DiscoveryTop10Window.AllTime)
        {
            return await GetAllTimeTop10Async(metric, take, ct).ConfigureAwait(false);
        }

        DateTimeOffset windowStart = DiscoveryTimeWindow.GetWindowStartUtc(window, utcNow)!.Value;

        IQueryable<CourseActivityFact> factQuery = dbContext.CourseActivityFacts
            .AsNoTracking()
            .Where(f => f.OccurredAt >= windowStart);

        factQuery = metric switch
        {
            DiscoveryTop10Metric.Learners => factQuery.Where(f => f.ActivityType == CourseActivityType.EnrollmentNew),
            DiscoveryTop10Metric.Reviews => factQuery.Where(f => f.ActivityType == CourseActivityType.ReviewNew),
            DiscoveryTop10Metric.Nominations => factQuery.Where(f =>
                f.ActivityType == CourseActivityType.NominationNew
                || f.ActivityType == CourseActivityType.NominationWithdrawn),
            _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, null),
        };

        List<CourseActivityFact> windowFacts = await factQuery.ToListAsync(ct).ConfigureAwait(false);
        if (windowFacts.Count == 0)
        {
            return [];
        }

        Dictionary<Guid, int> countsByCourse = [];
        foreach (CourseActivityFact fact in windowFacts)
        {
            int delta = fact.ActivityType == CourseActivityType.NominationWithdrawn ? -1 : 1;
            countsByCourse[fact.CourseId] = countsByCourse.GetValueOrDefault(fact.CourseId) + delta;
        }

        Guid[] positiveCourseIds = countsByCourse
            .Where(static kv => kv.Value > 0)
            .Select(static kv => kv.Key)
            .ToArray();

        if (positiveCourseIds.Length == 0)
        {
            return [];
        }

        // Only include courses currently eligible in dsc_course_entry (excludes ONLY_ME/hidden/deleted).
        List<CourseEntry> eligibleCourses = await dbContext.CourseEntries
            .AsNoTracking()
            .Where(e => positiveCourseIds.Contains(e.CourseId))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return eligibleCourses
            .Select(c => new Top10CourseCount(c, countsByCourse[c.CourseId]))
            .OrderByDescending(static r => r.Count)
            .ThenByDescending(static r => r.Course.LastUpdatedAt)
            .ThenBy(static r => r.Course.CourseId)
            .Take(take)
            .ToArray();
    }

    public async Task AddSearchHistoryAsync(SearchHistoryEntry entry, CancellationToken ct = default)
    {
        await dbContext.SearchHistories.AddAsync(entry, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SearchHistoryEntry>> ListSearchHistoryAsync(
        Guid userId,
        int limit,
        CancellationToken ct = default)
    {
        int take = Math.Clamp(limit, 1, 50);
        return await dbContext.SearchHistories
            .AsNoTracking()
            .Where(h => h.UserId == userId)
            .OrderByDescending(h => h.CreatedAt)
            .ThenByDescending(h => h.Id)
            .Take(take)
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<Top10CourseCount>> GetAllTimeTop10Async(
        DiscoveryTop10Metric metric,
        int take,
        CancellationToken ct)
    {
        IQueryable<CourseEntry> baseQuery = dbContext.CourseEntries.AsNoTracking();

        List<CourseEntry> entries = metric switch
        {
            DiscoveryTop10Metric.Learners => await baseQuery
                .Where(e => e.LearnerCount > 0)
                .OrderByDescending(e => e.LearnerCount)
                .ThenByDescending(e => e.LastUpdatedAt)
                .ThenBy(e => e.CourseId)
                .Take(take)
                .ToListAsync(ct)
                .ConfigureAwait(false),

            DiscoveryTop10Metric.Reviews => await baseQuery
                .Where(e => e.ReviewCount > 0)
                .OrderByDescending(e => e.ReviewCount)
                .ThenByDescending(e => e.LastUpdatedAt)
                .ThenBy(e => e.CourseId)
                .Take(take)
                .ToListAsync(ct)
                .ConfigureAwait(false),

            DiscoveryTop10Metric.Nominations => await baseQuery
                .Where(e => e.NominationCount > 0)
                .OrderByDescending(e => e.NominationCount)
                .ThenByDescending(e => e.LastUpdatedAt)
                .ThenBy(e => e.CourseId)
                .Take(take)
                .ToListAsync(ct)
                .ConfigureAwait(false),

            _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, null),
        };

        return entries
            .Select(e => new Top10CourseCount(
                e,
                metric switch
                {
                    DiscoveryTop10Metric.Learners => (int)e.LearnerCount,
                    DiscoveryTop10Metric.Reviews => (int)e.ReviewCount,
                    DiscoveryTop10Metric.Nominations => (int)e.NominationCount,
                    _ => 0,
                }))
            .ToArray();
    }

    private static IOrderedQueryable<CourseEntry> ApplySort(
        IQueryable<CourseEntry> query,
        DiscoverySortOption sort) => sort switch
    {
        DiscoverySortOption.RecentlyUpdated => query
            .OrderByDescending(e => e.LastUpdatedAt)
            .ThenBy(e => e.CourseId),
        DiscoverySortOption.NewestLaunch => query
            .OrderByDescending(e => e.FirstPublishedAt)
            .ThenBy(e => e.CourseId),
        DiscoverySortOption.MostReviewed => query
            .OrderByDescending(e => e.ReviewCount)
            .ThenByDescending(e => e.LastUpdatedAt)
            .ThenBy(e => e.CourseId),
        DiscoverySortOption.MostNominated => query
            .OrderByDescending(e => e.NominationCount)
            .ThenByDescending(e => e.LastUpdatedAt)
            .ThenBy(e => e.CourseId),
        DiscoverySortOption.MostLearners => query
            .OrderByDescending(e => e.LearnerCount)
            .ThenByDescending(e => e.LastUpdatedAt)
            .ThenBy(e => e.CourseId),
        DiscoverySortOption.MostCommented => query
            .OrderByDescending(e => e.CommentCount)
            .ThenByDescending(e => e.LastUpdatedAt)
            .ThenBy(e => e.CourseId),
        _ => query
            .OrderByDescending(e => e.LastUpdatedAt)
            .ThenBy(e => e.CourseId),
    };

    private static bool IsDuplicateKeyException(DbUpdateException exception)
    {
        Exception? current = exception.InnerException;
        while (current is not null)
        {
            if (current is MySqlException mysqlEx && mysqlEx.Number == 1062)
            {
                return true;
            }

            current = current.InnerException;
        }

        return false;
    }
}
