using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Application.Common;
using BrainMemo.Discovery.Contracts.Dtos;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Learning.Contracts;
using BrainMemo.Learning.Contracts.Dtos;
using BrainMemo.SharedKernel.Pagination;
using BrainMemo.SharedKernel.Results;
using MediatR;
using Microsoft.Extensions.Logging;

namespace BrainMemo.Discovery.Application.Queries.GetHome;

public sealed record GetHomeQuery(Guid? ViewerUserId) : IRequest<Result<DiscoveryHomeDto>>;

internal sealed class GetHomeQueryHandler(
    IDiscoveryRepository repository,
    ILearningContract learningContract,
    DiscoveryCourseCardMapper cardMapper,
    ILogger<GetHomeQueryHandler> logger) : IRequestHandler<GetHomeQuery, Result<DiscoveryHomeDto>>
{
    private const int SectionLimit = 12;

    public async Task<Result<DiscoveryHomeDto>> Handle(GetHomeQuery request, CancellationToken cancellationToken)
    {
        IReadOnlyList<CourseEntry> recentlyUpdatedEntries = await repository
            .ListRecentlyUpdatedAsync(SectionLimit, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<CourseEntry> recommendedEntries = await repository
            .ListRandomRecommendedAsync(SectionLimit, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<DiscoveryCourseCardDto> recentlyUpdated = await cardMapper
            .MapCardsAsync(recentlyUpdatedEntries, request.ViewerUserId, ct: cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<DiscoveryCourseCardDto> recommended = await cardMapper
            .MapCardsAsync(recommendedEntries, request.ViewerUserId, ct: cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<DiscoveryCourseCardDto> inProgress = [];
        if (request.ViewerUserId.HasValue && request.ViewerUserId.Value != Guid.Empty)
        {
            inProgress = await LoadInProgressCoursesAsync(request.ViewerUserId.Value, cancellationToken)
                .ConfigureAwait(false);
        }

        return Result.Success(new DiscoveryHomeDto(recentlyUpdated, recommended, inProgress));
    }

    private async Task<IReadOnlyList<DiscoveryCourseCardDto>> LoadInProgressCoursesAsync(
        Guid userId,
        CancellationToken ct)
    {
        try
        {
            Result<Page<Guid>> inProgressPage = learningContract.ListInProgressCourses(userId, afterId: null, limit: SectionLimit);
            if (inProgressPage.IsFailure || inProgressPage.Value.Items.Count == 0)
            {
                return [];
            }

            IReadOnlyList<Guid> orderedCourseIds = inProgressPage.Value.Items;
            IReadOnlyList<CourseEntry> entries = await repository
                .GetCourseEntriesByIdsAsync(orderedCourseIds, ct)
                .ConfigureAwait(false);

            if (entries.Count == 0)
            {
                return [];
            }

            Dictionary<Guid, CourseEntry> byId = entries.ToDictionary(static e => e.CourseId);
            List<CourseEntry> orderedEntries = [];
            Dictionary<Guid, double> progressMap = [];

            foreach (Guid courseId in orderedCourseIds)
            {
                if (!byId.TryGetValue(courseId, out CourseEntry? entry))
                {
                    continue;
                }

                orderedEntries.Add(entry);
                Result<CourseProgressDto> progressResult = learningContract.GetCourseProgress(userId, courseId);
                if (progressResult.IsSuccess)
                {
                    progressMap[courseId] = progressResult.Value.Percent;
                }
            }

            return await cardMapper
                .MapCardsAsync(orderedEntries, userId, progressMap, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to load in-progress courses for UserId={UserId}; returning empty list.", userId);
            return [];
        }
    }
}
