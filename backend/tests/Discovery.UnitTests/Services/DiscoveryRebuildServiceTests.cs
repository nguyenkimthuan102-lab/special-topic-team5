using BrainMemo.Content.Contracts.Events;
using BrainMemo.Course.Contracts.Dtos;
using BrainMemo.Course.Contracts.Events;
using BrainMemo.Discovery.Application.EventHandlers;
using BrainMemo.Discovery.Application.Services;
using BrainMemo.Discovery.Contracts.Dtos;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;
using BrainMemo.Discovery.Infrastructure.Persistence;
using BrainMemo.Profile.Contracts.Dtos;
using BrainMemo.SharedKernel.Pagination;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Discovery.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Discovery.UnitTests.Services;

public sealed class DiscoveryRebuildServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RebuildAsync_IsIdempotentAcrossRepeatedRuns_PrunesStaleEntriesAndRetriesTransientErrors()
    {
        await using DiscoveryDbContext db = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository repo = new(db);
        FakeCourseContract courses = new();
        FakeContentContract content = new();
        FakeProfileContract profiles = new();
        FixedClock clock = new(Now);

        Guid ownerId = UuidV7.NewGuid();
        Guid activeCourseId = UuidV7.NewGuid();
        Guid staleCourseId = UuidV7.NewGuid();
        Guid learner1 = UuidV7.NewGuid();
        Guid learner2 = UuidV7.NewGuid();

        profiles.Profiles[ownerId] = new DisplayInfoDto(ownerId, "Giảng viên Rebuild", null);
        content.PublishedChapterCounts[activeCourseId] = 4;

        // Pre-seed a stale course that no longer exists in upstream snapshots
        await repo.AddCourseEntryAsync(CourseEntry.Create(
            staleCourseId, ownerId, "Stale", "Stale Course", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, null, 1, Now.AddDays(-10), Now));
        await repo.SaveChangesAsync();

        courses.Snapshots.Add(new CourseSnapshotDto(
            activeCourseId, ownerId, "Khóa học Chuẩn", "Mô tả", "PUBLIC", "UPDATING",
            ["dotnet", "clean"], Revision: 7, CreatedAt: Now.AddDays(-5), UpdatedAt: Now.AddHours(-1)));

        courses.EnrollmentFacts.Add(new EnrollmentFactDto(
            UuidV7.NewGuid(), activeCourseId, learner1, "ACTIVE", Now.AddDays(-2), Now.AddDays(-2)));
        courses.EnrollmentFacts.Add(new EnrollmentFactDto(
            UuidV7.NewGuid(), activeCourseId, learner2, "LEFT", Now.AddDays(-3), Now.AddDays(-1)));

        courses.NominationFacts.Add(new NominationFactDto(
            UuidV7.NewGuid(), activeCourseId, learner1, Now.AddDays(-1), WithdrawnAt: null, IsActive: true));
        courses.NominationFacts.Add(new NominationFactDto(
            UuidV7.NewGuid(), activeCourseId, learner2, Now.AddDays(-2), WithdrawnAt: Now.AddHours(-5), IsActive: false));

        // Simulate 1 transient failure on ListCourseSnapshots -> should recover on retry #2
        courses.SnapshotFailuresBeforeSuccess = 1;

        DiscoveryRebuildService service = new(
            repo, courses, content, profiles, clock, NullLogger<DiscoveryRebuildService>.Instance);

        // Run #1
        Result<DiscoveryRebuildReportDto> firstRun = await service.RebuildAsync();
        Assert.True(firstRun.IsSuccess);
        Assert.Equal(1, firstRun.Value.CoursesUpserted);
        Assert.Equal(1, firstRun.Value.CoursesRemoved);
        Assert.Equal(2, firstRun.Value.EnrollmentFactsSynced);
        Assert.Equal(3, firstRun.Value.NominationFactsSynced); // 2 NEW + 1 WITHDRAWN
        Assert.Equal(0, firstRun.Value.ErrorsCount);

        Assert.Null(await repo.GetCourseEntryAsync(staleCourseId));
        CourseEntry? rebuilt = await repo.GetCourseEntryAsync(activeCourseId);
        Assert.NotNull(rebuilt);
        Assert.Equal("Giảng viên Rebuild", rebuilt!.OwnerDisplayName);
        Assert.Equal(1u, rebuilt.LearnerCount);      // only learner1 is ACTIVE
        Assert.Equal(1u, rebuilt.NominationCount);   // only learner1 is active nomination
        Assert.Equal(4u, rebuilt.PublishedChapterCount);
        Assert.Equal(7u, rebuilt.SourceRevision);

        int factsAfterRun1 = await db.CourseActivityFacts.CountAsync();
        Assert.Equal(5, factsAfterRun1);

        // Run #2 and Run #3 -> 100% idempotent, 0 new duplicate facts, identical counters
        Result<DiscoveryRebuildReportDto> secondRun = await service.RebuildAsync();
        Result<DiscoveryRebuildReportDto> thirdRun = await service.RebuildAsync();

        Assert.True(secondRun.IsSuccess);
        Assert.True(thirdRun.IsSuccess);
        Assert.Equal(0, secondRun.Value.CoursesRemoved);
        Assert.Equal(0, secondRun.Value.EnrollmentFactsSynced);
        Assert.Equal(0, secondRun.Value.NominationFactsSynced);
        Assert.Equal(factsAfterRun1, await db.CourseActivityFacts.CountAsync());

        CourseEntry? afterThird = await repo.GetCourseEntryAsync(activeCourseId);
        Assert.Equal(1u, afterThird!.LearnerCount);
        Assert.Equal(1u, afterThird.NominationCount);
        Assert.Equal(4u, afterThird.PublishedChapterCount);
    }

    [Fact]
    public async Task RebuildAsync_PreservesPrivateCoursesAndExcludesOnlyMeHiddenDeleted_AcrossRepeatedRuns()
    {
        await using DiscoveryDbContext db = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository repo = new(db);
        FakeCourseContract courses = new();
        FakeContentContract content = new();
        FakeProfileContract profiles = new();
        FixedClock clock = new(Now);

        Guid ownerId = UuidV7.NewGuid();
        Guid publicCourseId = UuidV7.NewGuid();
        Guid privateCourseId = UuidV7.NewGuid();
        Guid onlyMeCourseId = UuidV7.NewGuid();
        Guid hiddenOrDeletedCourseId = UuidV7.NewGuid();

        profiles.Profiles[ownerId] = new DisplayInfoDto(ownerId, "Giảng viên A", null);
        content.PublishedChapterCounts[publicCourseId] = 3;
        content.PublishedChapterCounts[privateCourseId] = 2;

        // Pre-seed via real-time CourseUpserted: PUBLIC + PRIVATE + a formerly visible course now hidden/deleted
        CourseUpsertedEventHandler upsertHandler = new(
            repo, profiles, content, clock, NullLogger<CourseUpsertedEventHandler>.Instance);

        await upsertHandler.HandleAsync(new CourseUpserted(
            UuidV7.NewGuid(), Now.AddHours(-2), publicCourseId, Eligible: true, Revision: 2,
            "Public Course", "Mô tả Public", "PUBLIC", "UPDATING", ["dotnet"], ownerId));
        await upsertHandler.HandleAsync(new CourseUpserted(
            UuidV7.NewGuid(), Now.AddHours(-1), privateCourseId, Eligible: true, Revision: 3,
            "Private Course", "Mô tả Private", "PRIVATE", "COMPLETED", ["private-study"], ownerId));
        await upsertHandler.HandleAsync(new CourseUpserted(
            UuidV7.NewGuid(), Now.AddHours(-1), onlyMeCourseId, Eligible: false, Revision: 1));
        await upsertHandler.HandleAsync(new CourseUpserted(
            UuidV7.NewGuid(), Now.AddHours(-3), hiddenOrDeletedCourseId, Eligible: true, Revision: 1,
            "Will Be Hidden", "Desc", "PUBLIC", "UPDATING", ["old"], ownerId));

        // Upstream snapshots return PUBLIC + PRIVATE (and even defensively test an unexpected ONLY_ME snapshot)
        courses.Snapshots.Add(new CourseSnapshotDto(
            publicCourseId, ownerId, "Public Course", "Mô tả Public", "PUBLIC", "UPDATING",
            ["dotnet"], Revision: 2, CreatedAt: Now.AddDays(-5), UpdatedAt: Now.AddHours(-2)));
        courses.Snapshots.Add(new CourseSnapshotDto(
            privateCourseId, ownerId, "Private Course", "Mô tả Private", "PRIVATE", "COMPLETED",
            ["private-study"], Revision: 3, CreatedAt: Now.AddDays(-4), UpdatedAt: Now.AddHours(-1)));
        courses.Snapshots.Add(new CourseSnapshotDto(
            onlyMeCourseId, ownerId, "Leaked OnlyMe", "Should Never Enter Discovery", "ONLY_ME", "UPDATING",
            ["secret"], Revision: 1, CreatedAt: Now.AddDays(-1), UpdatedAt: Now));

        DiscoveryRebuildService service = new(
            repo, courses, content, profiles, clock, NullLogger<DiscoveryRebuildService>.Instance);

        // Run #1: PRIVATE is preserved, hidden/deleted is pruned, ONLY_ME is excluded
        Result<DiscoveryRebuildReportDto> run1 = await service.RebuildAsync();
        Assert.True(run1.IsSuccess);
        Assert.Equal(2, run1.Value.CoursesUpserted);
        Assert.Equal(1, run1.Value.CoursesRemoved);

        CourseEntry? pubEntry = await repo.GetCourseEntryAsync(publicCourseId);
        CourseEntry? privEntry = await repo.GetCourseEntryAsync(privateCourseId);
        Assert.NotNull(pubEntry);
        Assert.NotNull(privEntry);
        Assert.Equal(DiscoveryAccessMode.Public, pubEntry!.AccessMode);
        Assert.Equal(DiscoveryAccessMode.Private, privEntry!.AccessMode);
        Assert.Equal("Private Course", privEntry.Name);
        Assert.Equal(["private-study"], privEntry.GetTags());
        Assert.Null(await repo.GetCourseEntryAsync(onlyMeCourseId));
        Assert.Null(await repo.GetCourseEntryAsync(hiddenOrDeletedCourseId));

        // Run #2: idempotent — PRIVATE is still preserved with 0 removals
        Result<DiscoveryRebuildReportDto> run2 = await service.RebuildAsync();
        Assert.True(run2.IsSuccess);
        Assert.Equal(2, run2.Value.CoursesUpserted);
        Assert.Equal(0, run2.Value.CoursesRemoved);
        Assert.NotNull(await repo.GetCourseEntryAsync(privateCourseId));
    }

    [Fact]
    public async Task RealtimeEventsAndRebuild_ProduceEquivalentReadModelStateForPublicAndPrivateCourses()
    {
        Guid ownerId = UuidV7.NewGuid();
        Guid learnerId = UuidV7.NewGuid();
        Guid publicCourseId = UuidV7.NewGuid();
        Guid privateCourseId = UuidV7.NewGuid();
        DateTimeOffset updatedAt = Now.AddHours(-1);

        FakeProfileContract profiles = new();
        profiles.Profiles[ownerId] = new DisplayInfoDto(ownerId, "Giảng viên Parity", null);

        FakeContentContract content = new();
        content.PublishedChapterCounts[publicCourseId] = 2;
        content.PublishedChapterCounts[privateCourseId] = 1;

        // Path A: Real-time event pipeline
        await using DiscoveryDbContext realtimeDb = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository realtimeRepo = new(realtimeDb);
        FixedClock clock = new(Now);

        CourseUpsertedEventHandler upsertHandler = new(
            realtimeRepo, profiles, content, clock, NullLogger<CourseUpsertedEventHandler>.Instance);
        EnrollmentChangedEventHandler enrollHandler = new(
            realtimeRepo, clock, NullLogger<EnrollmentChangedEventHandler>.Instance);
        NominationChangedEventHandler nomHandler = new(
            realtimeRepo, clock, NullLogger<NominationChangedEventHandler>.Instance);
        ChapterPublishedEventHandler chapterHandler = new(
            realtimeRepo, content, clock, NullLogger<ChapterPublishedEventHandler>.Instance);

        await upsertHandler.HandleAsync(new CourseUpserted(
            UuidV7.NewGuid(), updatedAt, publicCourseId, Eligible: true, Revision: 4,
            "Khóa Công Khai", "Mô tả công khai", "PUBLIC", "UPDATING", ["csharp", "ddd"], ownerId));
        await upsertHandler.HandleAsync(new CourseUpserted(
            UuidV7.NewGuid(), updatedAt, privateCourseId, Eligible: true, Revision: 5,
            "Khóa Riêng Tư", "Mô tả riêng tư", "PRIVATE", "COMPLETED", ["private-group"], ownerId));

        await enrollHandler.HandleAsync(new EnrollmentChanged(
            UuidV7.NewGuid(), Now.AddMinutes(-30), privateCourseId, ownerId, learnerId, "APPROVE", "PENDING", "ACTIVE", true));
        await nomHandler.HandleAsync(new NominationChanged(
            UuidV7.NewGuid(), Now.AddMinutes(-20), privateCourseId, learnerId, IsActive: true));
        await chapterHandler.HandleAsync(new ChapterPublished(
            UuidV7.NewGuid(), updatedAt, UuidV7.NewGuid(), privateCourseId, 1, true, [], []));

        // Path B: Clean rebuild from upstream snapshots + facts
        await using DiscoveryDbContext rebuildDb = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository rebuildRepo = new(rebuildDb);
        FakeCourseContract courses = new();
        courses.Snapshots.Add(new CourseSnapshotDto(
            publicCourseId, ownerId, "Khóa Công Khai", "Mô tả công khai", "PUBLIC", "UPDATING",
            ["csharp", "ddd"], Revision: 4, CreatedAt: Now.AddDays(-2), UpdatedAt: updatedAt));
        courses.Snapshots.Add(new CourseSnapshotDto(
            privateCourseId, ownerId, "Khóa Riêng Tư", "Mô tả riêng tư", "PRIVATE", "COMPLETED",
            ["private-group"], Revision: 5, CreatedAt: Now.AddDays(-2), UpdatedAt: updatedAt));
        courses.EnrollmentFacts.Add(new EnrollmentFactDto(
            UuidV7.NewGuid(), privateCourseId, learnerId, "ACTIVE", Now.AddMinutes(-30), Now.AddMinutes(-30)));
        courses.NominationFacts.Add(new NominationFactDto(
            UuidV7.NewGuid(), privateCourseId, learnerId, Now.AddMinutes(-20), WithdrawnAt: null, IsActive: true));

        DiscoveryRebuildService rebuildService = new(
            rebuildRepo, courses, content, profiles, clock, NullLogger<DiscoveryRebuildService>.Instance);
        Result<DiscoveryRebuildReportDto> rebuildResult = await rebuildService.RebuildAsync();
        Assert.True(rebuildResult.IsSuccess);

        // Assert exact state parity for both PUBLIC and PRIVATE courses
        foreach (Guid courseId in new[] { publicCourseId, privateCourseId })
        {
            CourseEntry? fromEvents = await realtimeRepo.GetCourseEntryAsync(courseId);
            CourseEntry? fromRebuild = await rebuildRepo.GetCourseEntryAsync(courseId);

            Assert.NotNull(fromEvents);
            Assert.NotNull(fromRebuild);
            Assert.Equal(fromEvents!.OwnerUserId, fromRebuild!.OwnerUserId);
            Assert.Equal(fromEvents.OwnerDisplayName, fromRebuild.OwnerDisplayName);
            Assert.Equal(fromEvents.Name, fromRebuild.Name);
            Assert.Equal(fromEvents.Description, fromRebuild.Description);
            Assert.Equal(fromEvents.AccessMode, fromRebuild.AccessMode);
            Assert.Equal(fromEvents.CourseStatus, fromRebuild.CourseStatus);
            Assert.Equal(fromEvents.GetTags(), fromRebuild.GetTags());
            Assert.Equal(fromEvents.SourceRevision, fromRebuild.SourceRevision);
            Assert.Equal(fromEvents.LearnerCount, fromRebuild.LearnerCount);
            Assert.Equal(fromEvents.NominationCount, fromRebuild.NominationCount);
            Assert.Equal(fromEvents.PublishedChapterCount, fromRebuild.PublishedChapterCount);
            Assert.Equal(fromEvents.LastUpdatedAt, fromRebuild.LastUpdatedAt);
        }
    }

    [Fact]
    public async Task RebuildAsync_WhenLaterSnapshotPageFails_AbortsWithoutPruningExistingEntries()
    {
        await using DiscoveryDbContext db = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository repo = new(db);
        FakeCourseContract courses = new();
        FakeContentContract content = new();
        FakeProfileContract profiles = new();
        FixedClock clock = new(Now);

        Guid ownerId = UuidV7.NewGuid();
        Guid page1CourseId = UuidV7.NewGuid();
        Guid page2PrivateCourseId = UuidV7.NewGuid();

        // Both courses currently exist in Discovery
        await repo.AddCourseEntryAsync(CourseEntry.Create(
            page1CourseId, ownerId, "Author", "Page 1 Public", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, ["p1"], 1, Now, Now));
        await repo.AddCourseEntryAsync(CourseEntry.Create(
            page2PrivateCourseId, ownerId, "Author", "Page 2 Private", null, null,
            DiscoveryAccessMode.Private, DiscoveryCourseStatus.Updating, ["p2"], 1, Now, Now));
        await repo.SaveChangesAsync();

        // Page 1 returns 1 snapshot with HasMore=true; Page 2 fails on every retry
        courses.ListSnapshotsOverride = (afterId, _) =>
        {
            if (afterId is null)
            {
                CourseSnapshotDto snap1 = new(
                    page1CourseId, ownerId, "Page 1 Public", null, "PUBLIC", "UPDATING",
                    ["p1"], Revision: 2, CreatedAt: Now.AddDays(-1), UpdatedAt: Now);
                return Result.Success(new Page<CourseSnapshotDto>([snap1], page1CourseId, HasMore: true));
            }

            return Result.Failure<Page<CourseSnapshotDto>>(new Error("UPSTREAM_TIMEOUT", "Simulated page 2 failure."));
        };

        DiscoveryRebuildService service = new(
            repo, courses, content, profiles, clock, NullLogger<DiscoveryRebuildService>.Instance);

        Result<DiscoveryRebuildReportDto> result = await service.RebuildAsync();

        Assert.True(result.IsFailure);
        Assert.Equal("DISCOVERY_REBUILD_INCOMPLETE_SNAPSHOTS", result.Error.Code);

        // CRITICAL: Neither page 1 nor page 2 PRIVATE course was deleted!
        Assert.NotNull(await repo.GetCourseEntryAsync(page1CourseId));
        Assert.NotNull(await repo.GetCourseEntryAsync(page2PrivateCourseId));
        Assert.Equal(2, await db.CourseEntries.CountAsync());
    }
}
