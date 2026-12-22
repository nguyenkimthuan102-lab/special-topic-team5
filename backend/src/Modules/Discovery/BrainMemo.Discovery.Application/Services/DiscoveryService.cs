using BrainMemo.Assessment.Contracts;
using BrainMemo.BuildingBlocks.Abstractions.Storage;
using BrainMemo.Course.Contracts;
using CourseSnapshotDto = BrainMemo.Course.Contracts.Dtos.CourseSnapshotDto;
using BrainMemo.Discovery.Contracts;
using BrainMemo.Discovery.Contracts.Dtos;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Repositories;
using BrainMemo.Learning.Contracts;
using BrainMemo.Profile.Contracts;
using Microsoft.Extensions.Logging;

namespace BrainMemo.Discovery.Application.Services;

public sealed class DiscoveryService : IDiscoveryContract
{
    private static readonly TimeSpan CoverUrlTtl = TimeSpan.FromMinutes(30);

    private readonly ICourseEntryRepository _entryRepository;
    private readonly ICourseActivityFactRepository _factRepository;
    private readonly ISearchHistoryRepository _searchHistoryRepository;
    private readonly ILearningContract? _learningContract;
    private readonly ICourseContract? _courseContract;
    private readonly IProfileContract? _profileContract;
    private readonly IFileStorage? _fileStorage;
    private readonly IAssessmentContract? _assessmentContract;
    private readonly ILogger<DiscoveryService> _logger;

    public DiscoveryService(
        ICourseEntryRepository entryRepository,
        ICourseActivityFactRepository factRepository,
        ISearchHistoryRepository searchHistoryRepository,
        ILogger<DiscoveryService> logger,
        ILearningContract? learningContract = null,
        ICourseContract? courseContract = null,
        IProfileContract? profileContract = null,
        IFileStorage? fileStorage = null,
        IAssessmentContract? assessmentContract = null)
    {
        _entryRepository = entryRepository;
        _factRepository = factRepository;
        _searchHistoryRepository = searchHistoryRepository;
        _logger = logger;
        _learningContract = learningContract;
        _courseContract = courseContract;
        _profileContract = profileContract;
        _fileStorage = fileStorage;
        _assessmentContract = assessmentContract;
    }

    public async Task<HomeSectionsDto> GetHomeSectionsAsync(Guid? currentUserId, CancellationToken ct = default)
    {
        // 1. Mới cập nhật (FR-DSC-01): Top 10 last_updated_at DESC
        IReadOnlyList<CourseEntry> recentlyUpdatedEntries = await _entryRepository.GetRecentlyUpdatedAsync(10, ct);

        // 2. Đề xuất NGẪU NHIÊN mỗi lần tải, độc lập người dùng (FR-DSC-02)
        IReadOnlyList<CourseEntry> recommendedEntries = await _entryRepository.GetRecommendedRandomAsync(10, ct);

        // 3. Đang học dở nếu đăng nhập (FR-DSC-03)
        List<CourseEntry> orderedInProgressEntries = [];
        Dictionary<Guid, double> progressPercentByCourse = [];
        if (currentUserId.HasValue && _learningContract is not null)
        {
            try
            {
                var inProgressResult = _learningContract.ListInProgressCourses(currentUserId.Value, null, 10);
                if (inProgressResult.IsSuccess && inProgressResult.Value.Items.Count > 0)
                {
                    IReadOnlyList<CourseEntry> inProgressEntries = await _entryRepository.GetByIdsAsync(
                        inProgressResult.Value.Items,
                        ct);

                    Dictionary<Guid, CourseEntry> byId = inProgressEntries.ToDictionary(e => e.CourseId);
                    foreach (Guid courseId in inProgressResult.Value.Items)
                    {
                        if (!byId.TryGetValue(courseId, out CourseEntry? entry))
                        {
                            continue;
                        }

                        orderedInProgressEntries.Add(entry);
                        var progressResult = _learningContract.GetCourseProgress(currentUserId.Value, courseId);
                        if (progressResult.IsSuccess)
                        {
                            progressPercentByCourse[courseId] = progressResult.Value.Percent;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to retrieve in-progress courses for user {UserId}", currentUserId.Value);
            }
        }

        List<CourseEntry> allEntries = [.. recentlyUpdatedEntries, .. recommendedEntries, .. orderedInProgressEntries];
        var (ownerNames, coverUrls) = await ResolveCardMetadataAsync(allEntries, ct);

        List<CourseCardDto> recentlyUpdated = recentlyUpdatedEntries
            .Select(e => MapToCard(e, ownerNames, coverUrls))
            .ToList();

        List<CourseCardDto> recommended = recommendedEntries
            .Select(e => MapToCard(e, ownerNames, coverUrls))
            .ToList();

        List<CourseCardDto> inProgress = orderedInProgressEntries
            .Select(e => MapToCard(
                e,
                ownerNames,
                coverUrls,
                progressPercentByCourse.TryGetValue(e.CourseId, out double pct) ? pct : null))
            .ToList();

        return new HomeSectionsDto(recentlyUpdated, recommended, inProgress);
    }

    public async Task<PagedCourseCardsDto> SearchCoursesAsync(
        SearchCoursesFilter filter,
        Guid? currentUserId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // Lưu lịch sử tìm kiếm nếu đã đăng nhập và q không rỗng (FR-DSC-05)
        if (currentUserId.HasValue && !string.IsNullOrWhiteSpace(filter.Q))
        {
            try
            {
                await _searchHistoryRepository.AddAsync(new SearchHistory
                {
                    Id = Guid.NewGuid(),
                    UserId = currentUserId.Value,
                    QueryText = filter.Q.Trim(),
                    CreatedAt = DateTimeOffset.UtcNow,
                }, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to record search history for user {UserId}", currentUserId.Value);
            }
        }

        int page = Math.Max(1, filter.Page);
        int pageSize = Math.Clamp(filter.PageSize, 1, 50); // Phân trang <= 50 (NFR-03)

        (IReadOnlyList<CourseEntry> items, int totalCount) = await _entryRepository.SearchAsync(
            filter.Q,
            filter.Tag,
            filter.AccessMode,
            filter.Status,
            filter.Sort,
            page,
            pageSize,
            filter.OwnerId,
            ct);

        int totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

        var (ownerNames, coverUrls) = await ResolveCardMetadataAsync(items, ct);
        List<CourseCardDto> cards = items.Select(e => MapToCard(e, ownerNames, coverUrls)).ToList();
        PageMetaDto meta = new(page, pageSize, totalCount, totalPages);

        return new PagedCourseCardsDto(cards, meta);
    }

    public async Task<IReadOnlyList<Top10ItemDto>> GetTop10Async(
        string metric,
        string window,
        CancellationToken ct = default)
    {
        DateTimeOffset? since = window?.ToUpperInvariant() switch
        {
            "WEEK" => DateTimeOffset.UtcNow.AddDays(-7),
            "MONTH" => DateTimeOffset.UtcNow.AddDays(-30),
            _ => null, // ALL_TIME
        };

        IReadOnlyList<(Guid CourseId, int Count)> topFacts = await _factRepository.GetTop10Async(
            metric?.ToUpperInvariant() ?? "LEARNERS",
            since,
            10,
            ct);

        if (topFacts.Count == 0)
        {
            return [];
        }

        List<Guid> courseIds = topFacts.Select(f => f.CourseId).ToList();
        IReadOnlyList<CourseEntry> entries = await _entryRepository.GetByIdsAsync(courseIds, ct);
        Dictionary<Guid, CourseEntry> entryMap = entries.ToDictionary(e => e.CourseId);
        var (ownerNames, coverUrls) = await ResolveCardMetadataAsync(entries, ct);

        List<Top10ItemDto> results = [];
        int rank = 1;
        foreach ((Guid courseId, int count) in topFacts)
        {
            // Chỉ trả về nếu khóa học còn đủ điều kiện trong dsc_course_entry (FR-DSC-10)
            if (entryMap.TryGetValue(courseId, out CourseEntry? entry))
            {
                results.Add(new Top10ItemDto(rank++, count, MapToCard(entry, ownerNames, coverUrls)));
            }
        }

        return results;
    }

    public async Task<IReadOnlyList<SearchHistoryItemDto>> ListSearchHistoryAsync(
        Guid userId,
        CancellationToken ct = default)
    {
        IReadOnlyList<SearchHistory> history = await _searchHistoryRepository.GetRecentByUserIdAsync(userId, 20, ct);
        return history.Select(h => new SearchHistoryItemDto(h.QueryText, h.CreatedAt)).ToList();
    }

    public async Task<CourseRankingDto?> GetCourseRankingAsync(Guid courseId, CancellationToken ct = default)
    {
        CourseEntry? entry = await _entryRepository.GetByIdAsync(courseId, ct);
        if (entry is null)
        {
            return null;
        }

        int totalEligible = await _entryRepository.CountEligibleCoursesAsync(ct);
        int learnerRank = await _entryRepository.GetRankByLearnerCountAsync(courseId, ct);
        int nominationRank = await _entryRepository.GetRankByNominationCountAsync(courseId, ct);
        int reviewRank = await _entryRepository.GetRankByReviewCountAsync(courseId, ct);

        return new CourseRankingDto(
            courseId,
            learnerRank,
            nominationRank,
            reviewRank,
            entry.LearnerCount,
            entry.NominationCount,
            entry.ReviewCount,
            totalEligible);
    }

    public async Task<IReadOnlyList<LatestReviewItemDto>> GetLatestReviewsAsync(
        int limit = 10,
        CancellationToken ct = default)
    {
        if (_assessmentContract is null)
        {
            return [];
        }

        int clampedLimit = Math.Clamp(limit, 1, 50);
        var reviewResult = _assessmentContract.GetLatestCourseReviews(clampedLimit * 2);
        if (!reviewResult.IsSuccess || reviewResult.Value.Count == 0)
        {
            return [];
        }

        var rawReviews = reviewResult.Value;
        List<Guid> courseIds = rawReviews.Select(r => r.CourseId).Distinct().ToList();
        IReadOnlyList<CourseEntry> entries = await _entryRepository.GetByIdsAsync(courseIds, ct);
        Dictionary<Guid, CourseEntry> entryMap = entries.ToDictionary(e => e.CourseId);
        if (entryMap.Count == 0)
        {
            return [];
        }

        var (_, coverUrls) = await ResolveCardMetadataAsync(entries, ct);

        List<Guid> reviewerIds = rawReviews
            .Where(r => entryMap.ContainsKey(r.CourseId))
            .Select(r => r.UserId)
            .Distinct()
            .ToList();

        Dictionary<Guid, (string DisplayName, string? AvatarUrl)> reviewerProfiles = [];
        if (_profileContract is not null && reviewerIds.Count > 0)
        {
            try
            {
                var profileResult = await _profileContract.GetDisplayInfo(reviewerIds, ct);
                if (profileResult.IsSuccess)
                {
                    foreach (var p in profileResult.Value)
                    {
                        reviewerProfiles[p.UserId] = (p.DisplayName, p.AvatarUrl);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to resolve reviewer profiles for latest reviews.");
            }
        }

        List<LatestReviewItemDto> results = [];
        foreach (var r in rawReviews)
        {
            if (!entryMap.TryGetValue(r.CourseId, out CourseEntry? course))
            {
                continue;
            }

            string reviewerName = "Học viên";
            string? reviewerAvatar = null;
            if (reviewerProfiles.TryGetValue(r.UserId, out var profile))
            {
                reviewerName = string.IsNullOrWhiteSpace(profile.DisplayName) ? "Học viên" : profile.DisplayName;
                reviewerAvatar = profile.AvatarUrl;
            }

            string? coverUrl = !string.IsNullOrWhiteSpace(course.CoverStorageKey) && coverUrls.TryGetValue(course.CoverStorageKey, out string? resolved)
                ? resolved
                : null;

            results.Add(new LatestReviewItemDto(
                r.ReviewId,
                r.CourseId,
                course.Name,
                coverUrl,
                r.UserId,
                reviewerName,
                reviewerAvatar,
                r.Rating,
                r.CommentText,
                r.CreatedAt));

            if (results.Count >= clampedLimit)
            {
                break;
            }
        }

        return results;
    }

    public async Task<IReadOnlyList<RecentNominationItemDto>> GetRecentNominationsAsync(
        Guid? currentUserId,
        int limit = 10,
        CancellationToken ct = default)
    {
        int clampedLimit = Math.Clamp(limit, 1, 50);
        IReadOnlyList<(Guid CourseId, DateTimeOffset LatestOccurredAt)> recentFacts =
            await _factRepository.GetRecentlyNominatedCourseIdsAsync(clampedLimit * 2, ct);

        List<(CourseEntry Entry, DateTimeOffset NominatedAt)> matched = [];
        if (recentFacts.Count > 0)
        {
            IReadOnlyList<CourseEntry> entries = await _entryRepository.GetByIdsAsync(
                recentFacts.Select(f => f.CourseId),
                ct);
            Dictionary<Guid, CourseEntry> byId = entries.ToDictionary(e => e.CourseId);
            foreach ((Guid courseId, DateTimeOffset occurredAt) in recentFacts)
            {
                if (byId.TryGetValue(courseId, out CourseEntry? entry) && entry.NominationCount > 0)
                {
                    matched.Add((entry, occurredAt));
                    if (matched.Count >= clampedLimit)
                    {
                        break;
                    }
                }
            }
        }

        if (matched.Count == 0)
        {
            var (fallbackItems, _) = await _entryRepository.SearchAsync(
                null,
                null,
                null,
                null,
                "MOST_NOMINATED",
                1,
                clampedLimit,
                null,
                ct);

            foreach (CourseEntry entry in fallbackItems.Where(e => e.NominationCount > 0))
            {
                matched.Add((entry, entry.LastUpdatedAt));
            }
        }

        if (matched.Count == 0)
        {
            return [];
        }

        List<CourseEntry> matchedEntries = matched.Select(m => m.Entry).ToList();
        var (ownerNames, coverUrls) = await ResolveCardMetadataAsync(matchedEntries, ct);

        HashSet<Guid> viewerNominatedIds = [];
        if (currentUserId.HasValue && _courseContract is not null)
        {
            try
            {
                var nominatedResult = _courseContract.GetNominatedCourseIds(
                    currentUserId.Value,
                    matchedEntries.Select(e => e.CourseId).ToList());
                if (nominatedResult.IsSuccess)
                {
                    viewerNominatedIds = nominatedResult.Value;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to resolve viewer nominated course IDs for user {UserId}", currentUserId.Value);
            }
        }

        return matched.Select(m =>
        {
            CourseEntry entry = m.Entry;
            string ownerName = ResolveOwnerName(entry, ownerNames);
            string? coverUrl = !string.IsNullOrWhiteSpace(entry.CoverStorageKey) && coverUrls.TryGetValue(entry.CoverStorageKey, out string? resolved)
                ? resolved
                : null;

            return new RecentNominationItemDto(
                entry.CourseId,
                entry.Name,
                coverUrl,
                entry.OwnerUserId,
                ownerName,
                entry.NominationCount,
                entry.LearnerCount,
                entry.AvgRating,
                viewerNominatedIds.Contains(entry.CourseId),
                m.NominatedAt);
        }).ToList();
    }

    public async Task<IReadOnlyList<CourseCardDto>> GetRelatedCoursesAsync(
        Guid courseId,
        int limit = 4,
        CancellationToken ct = default)
    {
        CourseEntry? target = await _entryRepository.GetByIdAsync(courseId, ct);
        if (target is null)
        {
            return [];
        }

        IReadOnlyList<CourseEntry> related = await _entryRepository.GetRelatedCoursesAsync(
            courseId,
            target.TagList ?? [],
            Math.Clamp(limit, 1, 20),
            ct);

        if (related.Count == 0)
        {
            return [];
        }

        var (ownerNames, coverUrls) = await ResolveCardMetadataAsync(related, ct);
        return related.Select(e => MapToCard(e, ownerNames, coverUrls)).ToList();
    }

    public async Task<int> RebuildReadModelAsync(CancellationToken ct = default)
    {
        if (_courseContract is null)
        {
            _logger.LogWarning("Cannot rebuild Discovery read model: ICourseContract not available.");
            return 0;
        }

        _logger.LogInformation("Starting Discovery read model rebuild...");
        int processedCount = 0;
        Guid? afterId = null;

        while (!ct.IsCancellationRequested)
        {
            var snapshotResult = _courseContract.ListCourseSnapshots(afterId, 50);
            if (!snapshotResult.IsSuccess || snapshotResult.Value.Items.Count == 0)
            {
                break;
            }

            List<Guid> ownerIds = snapshotResult.Value.Items
                .Select(s => s.OwnerUserId)
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();

            Dictionary<Guid, string> ownerNames = [];
            if (_profileContract is not null && ownerIds.Count > 0)
            {
                try
                {
                    var profileResult = await _profileContract.GetDisplayInfo(ownerIds, ct);
                    if (profileResult.IsSuccess)
                    {
                        foreach (var p in profileResult.Value)
                        {
                            if (!string.IsNullOrWhiteSpace(p.DisplayName))
                            {
                                ownerNames[p.UserId] = p.DisplayName;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to resolve owner names during Discovery rebuild.");
                }
            }

            foreach (CourseSnapshotDto snapshot in snapshotResult.Value.Items)
            {
                bool eligible = (snapshot.AccessMode == "PUBLIC" || snapshot.AccessMode == "PRIVATE")
                    && (snapshot.Status == "UPDATING" || snapshot.Status == "COMPLETED" || snapshot.Status == "PAUSED");

                if (!eligible)
                {
                    await _entryRepository.DeleteAsync(snapshot.Id, ct);
                    continue;
                }

                CourseEntry? existing = await _entryRepository.GetByIdAsync(snapshot.Id, ct);
                string resolvedOwnerName = ownerNames.TryGetValue(snapshot.OwnerUserId, out string? profileName)
                    ? profileName
                    : (!string.IsNullOrWhiteSpace(existing?.OwnerDisplayName) ? existing.OwnerDisplayName : "Tác giả");

                CourseEntry entry = existing ?? new CourseEntry
                {
                    CourseId = snapshot.Id,
                    OwnerUserId = snapshot.OwnerUserId,
                    OwnerDisplayName = resolvedOwnerName,
                };

                entry.OwnerUserId = snapshot.OwnerUserId;
                entry.OwnerDisplayName = resolvedOwnerName;
                entry.Name = snapshot.Name;
                entry.Description = snapshot.Description;
                entry.AccessMode = snapshot.AccessMode;
                entry.CourseStatus = snapshot.Status;
                entry.TagList = snapshot.Tags;
                entry.CoverStorageKey = snapshot.CoverStorageKey ?? existing?.CoverStorageKey;
                entry.SourceRevision = snapshot.Revision;
                entry.LastUpdatedAt = snapshot.UpdatedAt;
                entry.SyncedAt = DateTimeOffset.UtcNow;

                await _entryRepository.UpsertAsync(entry, ct);
                processedCount++;
            }

            afterId = snapshotResult.Value.Items[^1].Id;
        }

        _logger.LogInformation("Discovery read model rebuild completed. Processed {Count} courses.", processedCount);
        return processedCount;
    }

    private async Task<(Dictionary<Guid, string> OwnerNames, Dictionary<string, string?> CoverUrls)> ResolveCardMetadataAsync(
        IReadOnlyCollection<CourseEntry> entries,
        CancellationToken ct)
    {
        Dictionary<Guid, string> ownerNames = [];
        Dictionary<string, string?> coverUrls = [];

        if (entries.Count == 0)
        {
            return (ownerNames, coverUrls);
        }

        if (_profileContract is not null)
        {
            List<Guid> missingOwnerIds = entries
                .Where(e => e.OwnerUserId != Guid.Empty
                    && (string.IsNullOrWhiteSpace(e.OwnerDisplayName)
                        || string.Equals(e.OwnerDisplayName, "Tác giả", StringComparison.Ordinal)))
                .Select(e => e.OwnerUserId)
                .Distinct()
                .ToList();

            if (missingOwnerIds.Count > 0)
            {
                try
                {
                    var profileResult = await _profileContract.GetDisplayInfo(missingOwnerIds, ct);
                    if (profileResult.IsSuccess)
                    {
                        foreach (var p in profileResult.Value)
                        {
                            if (!string.IsNullOrWhiteSpace(p.DisplayName))
                            {
                                ownerNames[p.UserId] = p.DisplayName;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to resolve missing owner display names.");
                }
            }
        }

        IEnumerable<string> distinctKeys = entries
            .Select(e => e.CoverStorageKey)
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k!)
            .Distinct(StringComparer.Ordinal);

        foreach (string key in distinctKeys)
        {
            if (key.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                coverUrls[key] = key;
                continue;
            }

            if (_fileStorage is null)
            {
                coverUrls[key] = key;
                continue;
            }

            try
            {
                coverUrls[key] = await _fileStorage.CreateDownloadUrl(key, CoverUrlTtl, null, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to resolve cover download URL for key {CoverKey}", key);
                coverUrls[key] = null;
            }
        }

        return (ownerNames, coverUrls);
    }

    private static string ResolveOwnerName(CourseEntry entry, IReadOnlyDictionary<Guid, string> ownerNames)
    {
        if (ownerNames.TryGetValue(entry.OwnerUserId, out string? resolved))
        {
            return resolved;
        }

        return entry.OwnerDisplayName;
    }

    private static CourseCardDto MapToCard(
        CourseEntry entry,
        IReadOnlyDictionary<Guid, string> ownerNames,
        IReadOnlyDictionary<string, string?> coverUrls,
        double? progressPercent = null)
    {
        string? coverUrl = !string.IsNullOrWhiteSpace(entry.CoverStorageKey)
            && coverUrls.TryGetValue(entry.CoverStorageKey, out string? resolvedCover)
                ? resolvedCover
                : null;

        return new CourseCardDto(
            entry.CourseId,
            entry.Name,
            coverUrl,
            new UserRefDto(entry.OwnerUserId, ResolveOwnerName(entry, ownerNames)),
            entry.AccessMode,
            entry.CourseStatus,
            entry.TagList ?? [],
            entry.LearnerCount,
            entry.AvgRating.HasValue ? (double)entry.AvgRating.Value : null,
            entry.ReviewCount,
            entry.NominationCount,
            progressPercent);
    }
}
