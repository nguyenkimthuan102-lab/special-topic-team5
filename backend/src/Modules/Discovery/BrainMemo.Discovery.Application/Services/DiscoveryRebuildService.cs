using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using BrainMemo.Content.Contracts;
using BrainMemo.Content.Contracts.Dtos;
using BrainMemo.Course.Contracts;
using BrainMemo.Course.Contracts.Dtos;
using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Contracts;
using BrainMemo.Discovery.Contracts.Dtos;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;
using BrainMemo.Profile.Contracts;
using BrainMemo.Profile.Contracts.Dtos;
using BrainMemo.SharedKernel.Pagination;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace BrainMemo.Discovery.Application.Services;

/// <summary>
/// Idempotently rebuilds <c>dsc_course_entry</c> and <c>dsc_course_activity_fact</c> from upstream contracts.
/// Safe to execute repeatedly without duplicating facts or drifting counters.
/// </summary>
internal sealed class DiscoveryRebuildService(
    IDiscoveryRepository repository,
    ICourseContract courseContract,
    IContentContract contentContract,
    IProfileContract profileContract,
    IClock clock,
    ILogger<DiscoveryRebuildService> logger) : IDiscoveryRebuildService
{
    private const int SnapshotBatchSize = 100;
    private const int FactBatchSize = 200;
    private const int MaxPageRetries = 3;

    public async Task<Result<DiscoveryRebuildReportDto>> RebuildAsync(CancellationToken ct = default)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        List<string> errors = [];

        logger.LogInformation("Starting Discovery read-model rebuild from upstream contracts.");

        // 1. Collect ALL eligible course snapshots before any mutation/pruning.
        // Never prune existing Discovery entries when snapshot pagination did not complete cleanly.
        (List<CourseSnapshotDto> snapshots, bool snapshotsCompleted) = LoadAllCourseSnapshots(errors, ct);
        if (!snapshotsCompleted)
        {
            stopwatch.Stop();
            logger.LogError(
                "Aborting Discovery rebuild without pruning because ListCourseSnapshots did not complete all pages (collected={Count}, errors={Errors}).",
                snapshots.Count,
                errors.Count);
            return Result.Failure<DiscoveryRebuildReportDto>(
                new Error("DISCOVERY_REBUILD_INCOMPLETE_SNAPSHOTS", string.Join(" | ", errors)));
        }

        // 2. Collect ALL enrollment & nomination facts before mutating aggregate counters.
        (List<EnrollmentFactDto> enrollmentFacts, bool enrollmentsCompleted) = LoadAllEnrollmentFacts(errors, ct);
        (List<NominationFactDto> nominationFacts, bool nominationsCompleted) = LoadAllNominationFacts(errors, ct);
        if (!enrollmentsCompleted || !nominationsCompleted)
        {
            stopwatch.Stop();
            logger.LogError(
                "Aborting Discovery rebuild without mutating counters because upstream facts did not complete all pages (enrollmentsCompleted={EnrollmentsCompleted}, nominationsCompleted={NominationsCompleted}).",
                enrollmentsCompleted,
                nominationsCompleted);
            return Result.Failure<DiscoveryRebuildReportDto>(
                new Error("DISCOVERY_REBUILD_INCOMPLETE_FACTS", string.Join(" | ", errors)));
        }

        // 3. Aggregate deterministic active counts per course
        Dictionary<Guid, uint> activeLearnersByCourse = enrollmentFacts
            .Where(static f => string.Equals(f.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            .GroupBy(static f => f.CourseId)
            .ToDictionary(static g => g.Key, static g => (uint)g.Count());

        Dictionary<Guid, uint> activeNominationsByCourse = nominationFacts
            .Where(static f => f.IsActive && f.WithdrawnAt is null)
            .GroupBy(static f => f.CourseId)
            .ToDictionary(static g => g.Key, static g => (uint)g.Count());

        // 4. Resolve owner display names in batches
        Dictionary<Guid, string> ownerNames = await LoadOwnerDisplayNamesAsync(snapshots, errors, ct)
            .ConfigureAwait(false);

        // 5. Upsert entries and prune stale entries not in upstream snapshots
        IReadOnlyList<CourseEntry> existingEntries = await repository
            .ListAllCourseEntriesAsync(ct)
            .ConfigureAwait(false);
        Dictionary<Guid, CourseEntry> existingByCourseId = existingEntries.ToDictionary(static e => e.CourseId);
        HashSet<Guid> validSnapshotIds = [];

        DateTimeOffset now = clock.UtcNow;
        int coursesUpserted = 0;

        foreach (CourseSnapshotDto snapshot in snapshots)
        {
            ct.ThrowIfCancellationRequested();

            if (!DiscoveryEnumCodec.TryParseAccessMode(snapshot.AccessMode, out DiscoveryAccessMode accessMode)
                || !DiscoveryEnumCodec.TryParseCourseStatus(snapshot.Status, out DiscoveryCourseStatus courseStatus))
            {
                continue;
            }

            validSnapshotIds.Add(snapshot.Id);
            existingByCourseId.TryGetValue(snapshot.Id, out CourseEntry? existing);
            string ownerName = ownerNames.TryGetValue(snapshot.OwnerUserId, out string? resolvedName)
                ? resolvedName
                : existing?.OwnerDisplayName ?? "Người dùng";

            uint learnerCount = activeLearnersByCourse.GetValueOrDefault(snapshot.Id, 0u);
            uint nominationCount = activeNominationsByCourse.GetValueOrDefault(snapshot.Id, 0u);
            (uint publishedChapters, DateTimeOffset? firstPublishedAt) = ResolvePublishedChapterMeta(
                snapshot.Id,
                snapshot.UpdatedAt,
                errors);

            if (existing is not null)
            {
                existing.ApplyRebuildSnapshot(
                    ownerUserId: snapshot.OwnerUserId,
                    ownerDisplayName: ownerName,
                    name: snapshot.Name,
                    description: snapshot.Description,
                    accessMode: accessMode,
                    courseStatus: courseStatus,
                    tags: snapshot.Tags,
                    revision: snapshot.Revision,
                    lastUpdatedAt: snapshot.UpdatedAt,
                    learnerCount: learnerCount,
                    nominationCount: nominationCount,
                    publishedChapterCount: publishedChapters,
                    firstPublishedAt: firstPublishedAt ?? existing.FirstPublishedAt,
                    syncedAt: now);
            }
            else
            {
                CourseEntry created = CourseEntry.Create(
                    courseId: snapshot.Id,
                    ownerUserId: snapshot.OwnerUserId,
                    ownerDisplayName: ownerName,
                    name: snapshot.Name,
                    description: snapshot.Description,
                    coverStorageKey: null,
                    accessMode: accessMode,
                    courseStatus: courseStatus,
                    tags: snapshot.Tags,
                    sourceRevision: snapshot.Revision,
                    lastUpdatedAt: snapshot.UpdatedAt,
                    syncedAt: now,
                    publishedChapterCount: publishedChapters,
                    firstPublishedAt: firstPublishedAt);

                created.ApplyRebuildSnapshot(
                    ownerUserId: snapshot.OwnerUserId,
                    ownerDisplayName: ownerName,
                    name: snapshot.Name,
                    description: snapshot.Description,
                    accessMode: accessMode,
                    courseStatus: courseStatus,
                    tags: snapshot.Tags,
                    revision: snapshot.Revision,
                    lastUpdatedAt: snapshot.UpdatedAt,
                    learnerCount: learnerCount,
                    nominationCount: nominationCount,
                    publishedChapterCount: publishedChapters,
                    firstPublishedAt: firstPublishedAt,
                    syncedAt: now);

                await repository.AddCourseEntryAsync(created, ct).ConfigureAwait(false);
            }

            coursesUpserted++;
        }

        int coursesRemoved = 0;
        foreach (CourseEntry stale in existingEntries)
        {
            if (!validSnapshotIds.Contains(stale.CourseId))
            {
                repository.RemoveCourseEntry(stale);
                coursesRemoved++;
            }
        }

        await repository.SaveChangesAsync(ct).ConfigureAwait(false);

        // 6. Sync activity facts idempotently using deterministic SourceEventIds
        int enrollmentFactsSynced = 0;
        foreach (EnrollmentFactDto fact in enrollmentFacts)
        {
            ct.ThrowIfCancellationRequested();
            if (fact.FirstEnrolledAt is null && !string.Equals(fact.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            DateTimeOffset occurredAt = fact.FirstEnrolledAt ?? fact.StatusChangedAt;
            CourseActivityFact entity = CourseActivityFact.Create(
                id: DeriveDeterministicGuid("dsc-enrollment-fact-id", fact.EnrollmentId),
                courseId: fact.CourseId,
                activityType: CourseActivityType.EnrollmentNew,
                userId: fact.UserId,
                sourceEventId: DeriveDeterministicGuid("dsc-enrollment-source", fact.EnrollmentId),
                occurredAt: occurredAt);

            if (await repository.TryInsertActivityFactAsync(entity, ct).ConfigureAwait(false))
            {
                enrollmentFactsSynced++;
            }
        }

        int nominationFactsSynced = 0;
        foreach (NominationFactDto fact in nominationFacts)
        {
            ct.ThrowIfCancellationRequested();

            CourseActivityFact createdFact = CourseActivityFact.Create(
                id: DeriveDeterministicGuid("dsc-nomination-new-id", fact.NominationId),
                courseId: fact.CourseId,
                activityType: CourseActivityType.NominationNew,
                userId: fact.UserId,
                sourceEventId: DeriveDeterministicGuid("dsc-nomination-new-source", fact.NominationId),
                occurredAt: fact.NominatedAt);

            if (await repository.TryInsertActivityFactAsync(createdFact, ct).ConfigureAwait(false))
            {
                nominationFactsSynced++;
            }

            if (fact.WithdrawnAt.HasValue)
            {
                CourseActivityFact withdrawnFact = CourseActivityFact.Create(
                    id: DeriveDeterministicGuid("dsc-nomination-withdrawn-id", fact.NominationId),
                    courseId: fact.CourseId,
                    activityType: CourseActivityType.NominationWithdrawn,
                    userId: fact.UserId,
                    sourceEventId: DeriveDeterministicGuid("dsc-nomination-withdrawn-source", fact.NominationId),
                    occurredAt: fact.WithdrawnAt.Value);

                if (await repository.TryInsertActivityFactAsync(withdrawnFact, ct).ConfigureAwait(false))
                {
                    nominationFactsSynced++;
                }
            }
        }

        stopwatch.Stop();

        DiscoveryRebuildReportDto report = new(
            CoursesUpserted: coursesUpserted,
            CoursesRemoved: coursesRemoved,
            EnrollmentFactsSynced: enrollmentFactsSynced,
            NominationFactsSynced: nominationFactsSynced,
            ErrorsCount: errors.Count,
            Errors: errors,
            DurationMs: stopwatch.ElapsedMilliseconds);

        logger.LogInformation(
            "Discovery rebuild finished in {DurationMs}ms: upserted={CoursesUpserted}, removed={CoursesRemoved}, enrollmentFacts={EnrollmentFacts}, nominationFacts={NominationFacts}, errors={ErrorsCount}.",
            report.DurationMs,
            report.CoursesUpserted,
            report.CoursesRemoved,
            report.EnrollmentFactsSynced,
            report.NominationFactsSynced,
            report.ErrorsCount);

        return Result.Success(report);
    }

    private (List<CourseSnapshotDto> Snapshots, bool CompletedAllPages) LoadAllCourseSnapshots(
        List<string> errors,
        CancellationToken ct)
    {
        List<CourseSnapshotDto> all = [];
        Guid? afterId = null;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            Result<Page<CourseSnapshotDto>> pageResult = ExecuteWithRetry(
                () => courseContract.ListCourseSnapshots(afterId, SnapshotBatchSize),
                "ListCourseSnapshots",
                errors);

            if (pageResult.IsFailure)
            {
                return (all, false);
            }

            Page<CourseSnapshotDto> page = pageResult.Value;
            all.AddRange(page.Items);

            if (!page.HasMore)
            {
                return (all, true);
            }

            if (page.AfterId is null || page.AfterId == afterId)
            {
                errors.Add("ListCourseSnapshots returned inconsistent pagination cursor (HasMore=true without advancing AfterId).");
                return (all, false);
            }

            afterId = page.AfterId;
        }
    }

    private (List<EnrollmentFactDto> Facts, bool CompletedAllPages) LoadAllEnrollmentFacts(
        List<string> errors,
        CancellationToken ct)
    {
        List<EnrollmentFactDto> all = [];
        DateTimeOffset? after = null;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            Result<Page<EnrollmentFactDto>> pageResult = ExecuteWithRetry(
                () => courseContract.ListEnrollmentFacts(after, FactBatchSize),
                "ListEnrollmentFacts",
                errors);

            if (pageResult.IsFailure)
            {
                return (all, false);
            }

            Page<EnrollmentFactDto> page = pageResult.Value;
            if (page.Items.Count == 0)
            {
                return (all, !page.HasMore);
            }

            all.AddRange(page.Items);
            DateTimeOffset nextAfter = page.Items[^1].StatusChangedAt;
            if (!page.HasMore)
            {
                return (all, true);
            }

            if (after.HasValue && nextAfter <= after.Value)
            {
                errors.Add("ListEnrollmentFacts returned non-advancing cursor while HasMore=true.");
                return (all, false);
            }

            after = nextAfter;
        }
    }

    private (List<NominationFactDto> Facts, bool CompletedAllPages) LoadAllNominationFacts(
        List<string> errors,
        CancellationToken ct)
    {
        List<NominationFactDto> all = [];
        DateTimeOffset? after = null;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            Result<Page<NominationFactDto>> pageResult = ExecuteWithRetry(
                () => courseContract.ListNominationFacts(after, FactBatchSize),
                "ListNominationFacts",
                errors);

            if (pageResult.IsFailure)
            {
                return (all, false);
            }

            Page<NominationFactDto> page = pageResult.Value;
            if (page.Items.Count == 0)
            {
                return (all, !page.HasMore);
            }

            all.AddRange(page.Items);
            DateTimeOffset nextAfter = page.Items[^1].NominatedAt;
            if (!page.HasMore)
            {
                return (all, true);
            }

            if (after.HasValue && nextAfter <= after.Value)
            {
                errors.Add("ListNominationFacts returned non-advancing cursor while HasMore=true.");
                return (all, false);
            }

            after = nextAfter;
        }
    }

    private async Task<Dictionary<Guid, string>> LoadOwnerDisplayNamesAsync(
        IReadOnlyList<CourseSnapshotDto> snapshots,
        List<string> errors,
        CancellationToken ct)
    {
        Dictionary<Guid, string> map = [];
        Guid[] distinctOwners = snapshots.Select(static s => s.OwnerUserId).Distinct().ToArray();

        for (int offset = 0; offset < distinctOwners.Length; offset += SnapshotBatchSize)
        {
            Guid[] chunk = distinctOwners.Skip(offset).Take(SnapshotBatchSize).ToArray();
            try
            {
                Result<IReadOnlyList<DisplayInfoDto>> result = await profileContract
                    .GetDisplayInfo(chunk, ct)
                    .ConfigureAwait(false);

                if (result.IsSuccess)
                {
                    foreach (DisplayInfoDto item in result.Value)
                    {
                        if (!string.IsNullOrWhiteSpace(item.DisplayName))
                        {
                            map[item.UserId] = item.DisplayName;
                        }
                    }
                }
                else
                {
                    errors.Add($"GetDisplayInfo failed: {result.Error.Code}");
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to batch-resolve owner display names during Discovery rebuild.");
                errors.Add($"GetDisplayInfo exception: {ex.GetType().Name}");
            }
        }

        return map;
    }

    private (uint Count, DateTimeOffset? FirstPublishedAt) ResolvePublishedChapterMeta(
        Guid courseId,
        DateTimeOffset fallbackPublishedAt,
        List<string> errors)
    {
        try
        {
            Result<int> countResult = contentContract.CountPublishedChapters(courseId);
            if (countResult.IsSuccess && countResult.Value > 0)
            {
                DateTimeOffset? firstPublishedAt = fallbackPublishedAt;
                Result<IReadOnlyList<ChapterInfoDto>> chaptersResult = contentContract.ListPublishedChapters(courseId);
                if (chaptersResult.IsSuccess && chaptersResult.Value.Count > 0)
                {
                    firstPublishedAt = fallbackPublishedAt;
                }

                return ((uint)countResult.Value, firstPublishedAt);
            }

            return (0u, null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to query published chapters for CourseId={CourseId} during rebuild.", courseId);
            errors.Add($"CountPublishedChapters({courseId}): {ex.GetType().Name}");
            return (0u, null);
        }
    }

    private Result<T> ExecuteWithRetry<T>(Func<Result<T>> operation, string operationName, List<string> errors)
    {
        for (int attempt = 1; attempt <= MaxPageRetries; attempt++)
        {
            try
            {
                Result<T> result = operation();
                if (result.IsSuccess)
                {
                    return result;
                }

                if (attempt == MaxPageRetries)
                {
                    errors.Add($"{operationName} failed: {result.Error.Code}");
                    return result;
                }
            }
            catch (Exception ex) when (attempt < MaxPageRetries)
            {
                logger.LogWarning(
                    ex,
                    "Transient error calling {OperationName} during Discovery rebuild (attempt {Attempt}/{MaxAttempts}).",
                    operationName,
                    attempt,
                    MaxPageRetries);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed calling {OperationName} during Discovery rebuild.", operationName);
                errors.Add($"{operationName} exception: {ex.GetType().Name}");
                return Result.Failure<T>(new Error("UPSTREAM_ERROR", $"Upstream contract {operationName} failed."));
            }
        }

        return Result.Failure<T>(new Error("UPSTREAM_ERROR", $"Upstream contract {operationName} exhausted retries."));
    }

    internal static Guid DeriveDeterministicGuid(string namespaceTag, Guid sourceId)
    {
        byte[] input = Encoding.UTF8.GetBytes($"{namespaceTag}:{sourceId:N}");
        byte[] hash = SHA256.HashData(input);
        byte[] guidBytes = new byte[16];
        Array.Copy(hash, guidBytes, 16);
        // Set RFC 4122 version 5 / variant bits for valid canonical UUID shape
        guidBytes[6] = (byte)((guidBytes[6] & 0x0F) | 0x50);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);
        return new Guid(guidBytes, bigEndian: true);
    }
}
