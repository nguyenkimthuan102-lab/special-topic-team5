namespace BrainMemo.Discovery.Contracts.Dtos;

public sealed record DiscoveryUserRefDto(
    Guid Id,
    string DisplayName,
    string? AvatarUrl = null);

public sealed record DiscoveryCourseCardDto(
    Guid Id,
    string Name,
    string? CoverUrl,
    DiscoveryUserRefDto Owner,
    string AccessMode,
    string Status,
    IReadOnlyList<string> Tags,
    int LearnerCount,
    double? RatingAvg,
    int RatingCount,
    int NominationCount,
    double? ProgressPercent);

public sealed record DiscoveryHomeDto(
    IReadOnlyList<DiscoveryCourseCardDto> RecentlyUpdated,
    IReadOnlyList<DiscoveryCourseCardDto> Recommended,
    IReadOnlyList<DiscoveryCourseCardDto> InProgress);

public sealed record DiscoveryPageMetaDto(
    int Page,
    int PageSize,
    long TotalItems,
    int TotalPages);

public sealed record DiscoverySearchResultDto(
    IReadOnlyList<DiscoveryCourseCardDto> Items,
    DiscoveryPageMetaDto Meta);

public sealed record DiscoveryTop10ItemDto(
    int Rank,
    int Count,
    DiscoveryCourseCardDto Course);

public sealed record DiscoverySearchHistoryItemDto(
    string QueryText,
    DateTimeOffset CreatedAt);

public sealed record DiscoveryRebuildReportDto(
    int CoursesUpserted,
    int CoursesRemoved,
    int EnrollmentFactsSynced,
    int NominationFactsSynced,
    int ErrorsCount,
    IReadOnlyList<string> Errors,
    long DurationMs);
