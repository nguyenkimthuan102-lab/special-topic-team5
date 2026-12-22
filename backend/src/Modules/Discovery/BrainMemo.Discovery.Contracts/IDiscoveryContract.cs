using BrainMemo.Discovery.Contracts.Dtos;

namespace BrainMemo.Discovery.Contracts;

public interface IDiscoveryContract
{
    Task<HomeSectionsDto> GetHomeSectionsAsync(Guid? currentUserId, CancellationToken ct = default);
    Task<PagedCourseCardsDto> SearchCoursesAsync(SearchCoursesFilter filter, Guid? currentUserId, CancellationToken ct = default);
    Task<IReadOnlyList<Top10ItemDto>> GetTop10Async(string metric, string window, CancellationToken ct = default);
    Task<IReadOnlyList<SearchHistoryItemDto>> ListSearchHistoryAsync(Guid userId, CancellationToken ct = default);
    Task<CourseRankingDto?> GetCourseRankingAsync(Guid courseId, CancellationToken ct = default);
    Task<IReadOnlyList<LatestReviewItemDto>> GetLatestReviewsAsync(int limit = 10, CancellationToken ct = default);
    Task<IReadOnlyList<RecentNominationItemDto>> GetRecentNominationsAsync(Guid? currentUserId, int limit = 10, CancellationToken ct = default);
    Task<IReadOnlyList<CourseCardDto>> GetRelatedCoursesAsync(Guid courseId, int limit = 4, CancellationToken ct = default);
}
