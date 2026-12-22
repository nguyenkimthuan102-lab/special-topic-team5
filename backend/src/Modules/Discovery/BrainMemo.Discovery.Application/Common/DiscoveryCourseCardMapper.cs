using BrainMemo.BuildingBlocks.Abstractions.Storage;
using BrainMemo.Course.Contracts;
using BrainMemo.Course.Contracts.Dtos;
using BrainMemo.Discovery.Contracts.Dtos;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;
using BrainMemo.Profile.Contracts;
using BrainMemo.Profile.Contracts.Dtos;
using BrainMemo.SharedKernel.Results;
using Microsoft.Extensions.Logging;

namespace BrainMemo.Discovery.Application.Common;

internal sealed class DiscoveryCourseCardMapper(
    IProfileContract profileContract,
    ICourseContract courseContract,
    ILogger<DiscoveryCourseCardMapper> logger,
    IFileStorage? fileStorage = null)
{
    private static readonly TimeSpan DownloadUrlTtl = TimeSpan.FromMinutes(15);

    public async Task<IReadOnlyList<DiscoveryCourseCardDto>> MapCardsAsync(
        IReadOnlyList<CourseEntry> entries,
        Guid? viewerUserId,
        IReadOnlyDictionary<Guid, double>? progressByCourseId = null,
        CancellationToken ct = default)
    {
        if (entries.Count == 0)
        {
            return [];
        }

        Dictionary<Guid, DisplayInfoDto> profileMap = await ResolveProfilesAsync(entries, ct).ConfigureAwait(false);
        Dictionary<Guid, string?> coverUrlMap = await ResolveCoverUrlsAsync(entries, viewerUserId, ct).ConfigureAwait(false);

        DiscoveryCourseCardDto[] cards = new DiscoveryCourseCardDto[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            CourseEntry entry = entries[i];
            profileMap.TryGetValue(entry.OwnerUserId, out DisplayInfoDto? ownerInfo);
            coverUrlMap.TryGetValue(entry.CourseId, out string? coverUrl);

            double? progress = null;
            if (progressByCourseId is not null && progressByCourseId.TryGetValue(entry.CourseId, out double pct))
            {
                progress = pct;
            }

            string ownerName = !string.IsNullOrWhiteSpace(ownerInfo?.DisplayName)
                ? ownerInfo.DisplayName
                : entry.OwnerDisplayName;

            cards[i] = new DiscoveryCourseCardDto(
                Id: entry.CourseId,
                Name: entry.Name,
                CoverUrl: coverUrl,
                Owner: new DiscoveryUserRefDto(
                    Id: entry.OwnerUserId,
                    DisplayName: ownerName,
                    AvatarUrl: ownerInfo?.AvatarUrl),
                AccessMode: entry.AccessMode.ToDbValue(),
                Status: entry.CourseStatus.ToDbValue(),
                Tags: entry.GetTags(),
                LearnerCount: (int)entry.LearnerCount,
                RatingAvg: entry.AvgRating.HasValue ? (double)entry.AvgRating.Value : null,
                RatingCount: (int)entry.ReviewCount,
                NominationCount: (int)entry.NominationCount,
                ProgressPercent: progress);
        }

        return cards;
    }

    private async Task<Dictionary<Guid, DisplayInfoDto>> ResolveProfilesAsync(
        IReadOnlyList<CourseEntry> entries,
        CancellationToken ct)
    {
        Guid[] ownerIds = entries.Select(static e => e.OwnerUserId).Distinct().ToArray();
        if (ownerIds.Length == 0)
        {
            return [];
        }

        try
        {
            Result<IReadOnlyList<DisplayInfoDto>> result = await profileContract
                .GetDisplayInfo(ownerIds, ct)
                .ConfigureAwait(false);

            if (result.IsSuccess)
            {
                return result.Value.ToDictionary(static p => p.UserId);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to enrich Discovery course cards with owner display info.");
        }

        return [];
    }

    private async Task<Dictionary<Guid, string?>> ResolveCoverUrlsAsync(
        IReadOnlyList<CourseEntry> entries,
        Guid? viewerUserId,
        CancellationToken ct)
    {
        Dictionary<Guid, string?> map = [];
        List<Guid> missingCoverIds = [];

        foreach (CourseEntry entry in entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.CoverStorageKey) && fileStorage is not null)
            {
                try
                {
                    string url = await fileStorage
                        .CreateDownloadUrl(entry.CoverStorageKey, DownloadUrlTtl, ct: ct)
                        .ConfigureAwait(false);
                    map[entry.CourseId] = url;
                    continue;
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Failed to sign Discovery cover URL for CourseId={CourseId}.", entry.CourseId);
                }
            }

            missingCoverIds.Add(entry.CourseId);
        }

        if (missingCoverIds.Count > 0)
        {
            try
            {
                Result<IReadOnlyList<CourseSummaryDto>> summaries = courseContract.GetCourseSummaries(
                    missingCoverIds.Distinct().ToArray(),
                    viewerUserId);

                if (summaries.IsSuccess)
                {
                    foreach (CourseSummaryDto summary in summaries.Value)
                    {
                        if (summary.Visible && !string.IsNullOrWhiteSpace(summary.CoverUrl))
                        {
                            map[summary.Id] = summary.CoverUrl;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Failed to enrich Discovery cover URLs from ICourseContract.");
            }
        }

        return map;
    }
}
