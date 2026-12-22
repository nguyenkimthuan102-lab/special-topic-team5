using BrainMemo.Content.Contracts.Events;
using BrainMemo.Course.Contracts.Events;
using BrainMemo.Discovery.Application.EventHandlers;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;
using BrainMemo.Discovery.Infrastructure.Persistence;
using BrainMemo.Profile.Contracts.Dtos;
using BrainMemo.Profile.Contracts.Events;
using BrainMemo.SharedKernel.Time;
using Discovery.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Discovery.UnitTests.EventHandlers;

public sealed class DiscoveryEventHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CourseUpserted_EligibleCourse_CreatesUpdatesAndIgnoresStaleOrDuplicateRevision()
    {
        await using DiscoveryDbContext db = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository repo = new(db);
        FakeProfileContract profiles = new();
        FakeContentContract content = new();
        FixedClock clock = new(BaseTime);

        Guid ownerId = UuidV7.NewGuid();
        Guid courseId = UuidV7.NewGuid();
        profiles.Profiles[ownerId] = new DisplayInfoDto(ownerId, "Nguyễn Văn A", null);
        content.PublishedChapterCounts[courseId] = 2;

        CourseUpsertedEventHandler handler = new(
            repo,
            profiles,
            content,
            clock,
            NullLogger<CourseUpsertedEventHandler>.Instance);

        // 1. Create revision 2
        await handler.HandleAsync(new CourseUpserted(
            UuidV7.NewGuid(), BaseTime, courseId, Eligible: true, Revision: 2,
            Name: "Lập trình C# Cơ bản", Description: "Mô tả v2",
            AccessMode: "PUBLIC", Status: "UPDATING", Tags: ["csharp", "backend"], OwnerUserId: ownerId));

        CourseEntry? entry = await repo.GetCourseEntryAsync(courseId);
        Assert.NotNull(entry);
        Assert.Equal("Lập trình C# Cơ bản", entry!.Name);
        Assert.Equal("Nguyễn Văn A", entry.OwnerDisplayName);
        Assert.Equal(2u, entry.SourceRevision);
        Assert.Equal(2u, entry.PublishedChapterCount);
        Assert.Equal(0u, entry.LearnerCount);
        Assert.Equal(0u, entry.CommentCount);
        Assert.Equal(0u, entry.ReviewCount);
        Assert.Null(entry.AvgRating);

        // 2. Stale revision 1 arrives late -> MUST be ignored
        await handler.HandleAsync(new CourseUpserted(
            UuidV7.NewGuid(), BaseTime.AddMinutes(-5), courseId, Eligible: true, Revision: 1,
            Name: "Tên cũ lỗi thời", Description: "Old",
            AccessMode: "PRIVATE", Status: "PAUSED", Tags: ["old"], OwnerUserId: ownerId));

        entry = await repo.GetCourseEntryAsync(courseId);
        Assert.Equal("Lập trình C# Cơ bản", entry!.Name);
        Assert.Equal(DiscoveryAccessMode.Public, entry.AccessMode);
        Assert.Equal(2u, entry.SourceRevision);

        // 3. Duplicate revision 2 -> MUST be ignored (no-op)
        await handler.HandleAsync(new CourseUpserted(
            UuidV7.NewGuid(), BaseTime.AddMinutes(1), courseId, Eligible: true, Revision: 2,
            Name: "Tên trùng revision", Description: "Dup",
            AccessMode: "PUBLIC", Status: "UPDATING", Tags: ["dup"], OwnerUserId: ownerId));

        entry = await repo.GetCourseEntryAsync(courseId);
        Assert.Equal("Lập trình C# Cơ bản", entry!.Name);

        // 4. Newer revision 3 -> updates cleanly
        await handler.HandleAsync(new CourseUpserted(
            UuidV7.NewGuid(), BaseTime.AddMinutes(10), courseId, Eligible: true, Revision: 3,
            Name: "Lập trình C# Nâng cao", Description: "Mô tả v3",
            AccessMode: "PRIVATE", Status: "COMPLETED", Tags: ["csharp", "advanced"], OwnerUserId: ownerId));

        entry = await repo.GetCourseEntryAsync(courseId);
        Assert.Equal("Lập trình C# Nâng cao", entry!.Name);
        Assert.Equal(DiscoveryAccessMode.Private, entry.AccessMode);
        Assert.Equal(DiscoveryCourseStatus.Completed, entry.CourseStatus);
        Assert.Equal(3u, entry.SourceRevision);
        Assert.Equal(["csharp", "advanced"], entry.GetTags());
    }

    [Fact]
    public async Task CourseUpserted_Ineligible_RemovesEntryButKeepsFacts_AndIgnoresStaleIneligible()
    {
        await using DiscoveryDbContext db = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository repo = new(db);
        FixedClock clock = new(BaseTime);

        Guid courseId = UuidV7.NewGuid();
        Guid ownerId = UuidV7.NewGuid();

        await repo.AddCourseEntryAsync(CourseEntry.Create(
            courseId, ownerId, "Author", "Khóa học", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, ["net"], 5, BaseTime, BaseTime));
        await repo.SaveChangesAsync();

        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(
            UuidV7.NewGuid(), courseId, CourseActivityType.EnrollmentNew, UuidV7.NewGuid(), UuidV7.NewGuid(), BaseTime));

        CourseUpsertedEventHandler handler = new(
            repo,
            new FakeProfileContract(),
            new FakeContentContract(),
            clock,
            NullLogger<CourseUpsertedEventHandler>.Instance);

        // Stale ineligible rev 4 < current rev 5 -> ignored
        await handler.HandleAsync(new CourseUpserted(UuidV7.NewGuid(), BaseTime, courseId, Eligible: false, Revision: 4));
        Assert.NotNull(await repo.GetCourseEntryAsync(courseId));

        // Current/newer ineligible rev 6 -> removes entry, preserves activity fact (§3.9.2)
        await handler.HandleAsync(new CourseUpserted(UuidV7.NewGuid(), BaseTime.AddMinutes(2), courseId, Eligible: false, Revision: 6));
        Assert.Null(await repo.GetCourseEntryAsync(courseId));
        Assert.Equal(1, await db.CourseActivityFacts.CountAsync(f => f.CourseId == courseId));
    }

    [Fact]
    public async Task CoursePermanentlyDeleted_RemovesBothEntryAndActivityFacts()
    {
        await using DiscoveryDbContext db = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository repo = new(db);

        Guid courseId = UuidV7.NewGuid();
        await repo.AddCourseEntryAsync(CourseEntry.Create(
            courseId, UuidV7.NewGuid(), "Author", "To Purge", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, null, 1, BaseTime, BaseTime));
        await repo.SaveChangesAsync();

        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(
            UuidV7.NewGuid(), courseId, CourseActivityType.EnrollmentNew, UuidV7.NewGuid(), UuidV7.NewGuid(), BaseTime));
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(
            UuidV7.NewGuid(), courseId, CourseActivityType.NominationNew, UuidV7.NewGuid(), UuidV7.NewGuid(), BaseTime));

        CoursePermanentlyDeletedEventHandler handler = new(repo, NullLogger<CoursePermanentlyDeletedEventHandler>.Instance);
        await handler.HandleAsync(new CoursePermanentlyDeleted(UuidV7.NewGuid(), BaseTime, courseId, "To Purge", UuidV7.NewGuid(), UuidV7.NewGuid()));

        Assert.Null(await repo.GetCourseEntryAsync(courseId));
        Assert.Equal(0, await db.CourseActivityFacts.CountAsync(f => f.CourseId == courseId));
    }

    [Fact]
    public async Task EnrollmentAndNominationHandlers_DeduplicateByEventIdAndUpdateCounters()
    {
        await using DiscoveryDbContext db = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository repo = new(db);
        FixedClock clock = new(BaseTime);

        Guid courseId = UuidV7.NewGuid();
        Guid ownerId = UuidV7.NewGuid();
        Guid learnerId = UuidV7.NewGuid();

        await repo.AddCourseEntryAsync(CourseEntry.Create(
            courseId, ownerId, "Author", "Course", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, null, 1, BaseTime, BaseTime));
        await repo.SaveChangesAsync();

        EnrollmentChangedEventHandler enrollmentHandler = new(repo, clock, NullLogger<EnrollmentChangedEventHandler>.Instance);
        Guid enrollEventId = UuidV7.NewGuid();
        EnrollmentChanged enrollEvt = new(enrollEventId, BaseTime, courseId, ownerId, learnerId, "ENROLL", null, "ACTIVE", true);

        await enrollmentHandler.HandleAsync(enrollEvt);
        await enrollmentHandler.HandleAsync(enrollEvt); // duplicate delivery

        CourseEntry? entry = await repo.GetCourseEntryAsync(courseId);
        Assert.Equal(1u, entry!.LearnerCount);
        Assert.Equal(1, await db.CourseActivityFacts.CountAsync(f => f.SourceEventId == enrollEventId));

        // Learner leaves course -> LearnerCount decrements to 0
        await enrollmentHandler.HandleAsync(new EnrollmentChanged(
            UuidV7.NewGuid(), BaseTime.AddMinutes(5), courseId, ownerId, learnerId, "LEAVE", "ACTIVE", "LEFT", false));

        entry = await repo.GetCourseEntryAsync(courseId);
        Assert.Equal(0u, entry!.LearnerCount);

        // Nomination + duplicate + withdraw
        NominationChangedEventHandler nomHandler = new(repo, clock, NullLogger<NominationChangedEventHandler>.Instance);
        Guid nomEventId = UuidV7.NewGuid();
        NominationChanged nomEvt = new(nomEventId, BaseTime, courseId, learnerId, IsActive: true);

        await nomHandler.HandleAsync(nomEvt);
        await nomHandler.HandleAsync(nomEvt); // duplicate delivery

        entry = await repo.GetCourseEntryAsync(courseId);
        Assert.Equal(1u, entry!.NominationCount);

        Guid withdrawEventId = UuidV7.NewGuid();
        await nomHandler.HandleAsync(new NominationChanged(withdrawEventId, BaseTime.AddMinutes(10), courseId, learnerId, IsActive: false));

        entry = await repo.GetCourseEntryAsync(courseId);
        Assert.Equal(0u, entry!.NominationCount);
        Assert.Equal(2, await db.CourseActivityFacts.CountAsync(f =>
            f.ActivityType == CourseActivityType.NominationNew || f.ActivityType == CourseActivityType.NominationWithdrawn));
    }

    [Fact]
    public async Task ChapterPublishedAndDeletedAndProfileUpdated_SyncReadModelIdempotently()
    {
        await using DiscoveryDbContext db = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository repo = new(db);
        FakeContentContract content = new();
        FixedClock clock = new(BaseTime);

        Guid courseId = UuidV7.NewGuid();
        Guid ownerId = UuidV7.NewGuid();
        await repo.AddCourseEntryAsync(CourseEntry.Create(
            courseId, ownerId, "Old Name", "Course", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, null, 1, BaseTime, BaseTime));
        await repo.SaveChangesAsync();

        ChapterPublishedEventHandler pubHandler = new(repo, content, clock, NullLogger<ChapterPublishedEventHandler>.Instance);
        content.PublishedChapterCounts[courseId] = 1;
        DateTimeOffset firstPubTime = BaseTime.AddHours(1);

        await pubHandler.HandleAsync(new ChapterPublished(UuidV7.NewGuid(), firstPubTime, UuidV7.NewGuid(), courseId, 1, true, [], []));
        await pubHandler.HandleAsync(new ChapterPublished(UuidV7.NewGuid(), firstPubTime.AddMinutes(5), UuidV7.NewGuid(), courseId, 1, true, [], []));

        CourseEntry? entry = await repo.GetCourseEntryAsync(courseId);
        Assert.Equal(1u, entry!.PublishedChapterCount);
        Assert.Equal(firstPubTime, entry.FirstPublishedAt);

        // Delete last published chapter -> clears FirstPublishedAt
        ChapterDeletedEventHandler delHandler = new(repo, content, clock, NullLogger<ChapterDeletedEventHandler>.Instance);
        content.PublishedChapterCounts[courseId] = 0;
        await delHandler.HandleAsync(new ChapterDeleted(UuidV7.NewGuid(), BaseTime.AddHours(2), UuidV7.NewGuid(), courseId, WasPublished: true));

        entry = await repo.GetCourseEntryAsync(courseId);
        Assert.Equal(0u, entry!.PublishedChapterCount);
        Assert.Null(entry.FirstPublishedAt);

        // ProfileUpdated -> refreshes OwnerDisplayName
        ProfileUpdatedEventHandler profileHandler = new(repo, clock);
        await profileHandler.HandleAsync(new ProfileUpdated(UuidV7.NewGuid(), BaseTime.AddHours(3), ownerId, "Tên Giảng Viên Mới", null));

        entry = await repo.GetCourseEntryAsync(courseId);
        Assert.Equal("Tên Giảng Viên Mới", entry!.OwnerDisplayName);
    }
}
