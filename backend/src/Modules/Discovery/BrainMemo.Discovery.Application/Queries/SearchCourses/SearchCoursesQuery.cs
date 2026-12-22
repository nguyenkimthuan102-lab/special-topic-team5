using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Application.Common;
using BrainMemo.Discovery.Contracts.Dtos;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;
using BrainMemo.SharedKernel.Pagination;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using MediatR;
using Microsoft.Extensions.Logging;

namespace BrainMemo.Discovery.Application.Queries.SearchCourses;

public sealed record SearchCoursesQuery(
    string? Query,
    string? Tag,
    string? AccessMode,
    string? Status,
    string? Sort,
    int Page,
    int PageSize,
    Guid? ViewerUserId) : IRequest<Result<DiscoverySearchResultDto>>;

internal sealed class SearchCoursesQueryHandler(
    IDiscoveryRepository repository,
    DiscoveryCourseCardMapper cardMapper,
    IClock clock,
    ILogger<SearchCoursesQueryHandler> logger) : IRequestHandler<SearchCoursesQuery, Result<DiscoverySearchResultDto>>
{
    public async Task<Result<DiscoverySearchResultDto>> Handle(
        SearchCoursesQuery request,
        CancellationToken cancellationToken)
    {
        DiscoveryAccessMode? accessMode = null;
        if (!string.IsNullOrWhiteSpace(request.AccessMode))
        {
            if (!DiscoveryEnumCodec.TryParseAccessMode(request.AccessMode, out DiscoveryAccessMode parsedAccess))
            {
                return Result.Failure<DiscoverySearchResultDto>(
                    Error.Validation("Chế độ truy cập không hợp lệ. Chỉ hỗ trợ PUBLIC hoặc PRIVATE."));
            }

            accessMode = parsedAccess;
        }

        DiscoveryCourseStatus? status = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!DiscoveryEnumCodec.TryParseCourseStatus(request.Status, out DiscoveryCourseStatus parsedStatus))
            {
                return Result.Failure<DiscoverySearchResultDto>(
                    Error.Validation("Trạng thái khóa học không hợp lệ. Chỉ hỗ trợ UPDATING, COMPLETED hoặc PAUSED."));
            }

            status = parsedStatus;
        }

        if (!DiscoveryEnumCodec.TryParseSortOption(request.Sort, out DiscoverySortOption sort))
        {
            return Result.Failure<DiscoverySearchResultDto>(
                Error.Validation("Tiêu chí sắp xếp không hợp lệ."));
        }

        PageRequest normalizedPage = new PageRequest(request.Page, request.PageSize).Normalize();
        string? normalizedQuery = string.IsNullOrWhiteSpace(request.Query) ? null : request.Query.Trim();
        string? normalizedTag = string.IsNullOrWhiteSpace(request.Tag) ? null : request.Tag.Trim();

        DiscoverySearchCriteria criteria = new(
            Query: normalizedQuery,
            Tag: normalizedTag,
            AccessMode: accessMode,
            Status: status,
            Sort: sort,
            Page: normalizedPage.Page,
            PageSize: normalizedPage.PageSize);

        (IReadOnlyList<CourseEntry> entries, long totalItems) = await repository
            .SearchCoursesAsync(criteria, cancellationToken)
            .ConfigureAwait(false);

        if (request.ViewerUserId.HasValue
            && request.ViewerUserId.Value != Guid.Empty
            && !string.IsNullOrWhiteSpace(normalizedQuery))
        {
            await TryRecordSearchHistoryAsync(request.ViewerUserId.Value, normalizedQuery, cancellationToken)
                .ConfigureAwait(false);
        }

        IReadOnlyList<DiscoveryCourseCardDto> cards = await cardMapper
            .MapCardsAsync(entries, request.ViewerUserId, ct: cancellationToken)
            .ConfigureAwait(false);

        int totalPages = totalItems == 0
            ? 0
            : (int)Math.Ceiling(totalItems / (double)normalizedPage.PageSize);

        DiscoveryPageMetaDto meta = new(
            Page: normalizedPage.Page,
            PageSize: normalizedPage.PageSize,
            TotalItems: totalItems,
            TotalPages: totalPages);

        return Result.Success(new DiscoverySearchResultDto(cards, meta));
    }

    private async Task TryRecordSearchHistoryAsync(Guid userId, string queryText, CancellationToken ct)
    {
        try
        {
            SearchHistoryEntry entry = SearchHistoryEntry.Create(
                id: UuidV7.NewGuid(),
                userId: userId,
                queryText: queryText,
                createdAt: clock.UtcNow);

            await repository.AddSearchHistoryAsync(entry, ct).ConfigureAwait(false);
            await repository.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to persist search history for UserId={UserId}.", userId);
        }
    }
}
