using BrainMemo.Discovery.Application.Common;
using BrainMemo.Discovery.Application.Queries.GetHome;
using BrainMemo.Discovery.Application.Queries.GetTop10;
using BrainMemo.Discovery.Application.Queries.ListSearchHistory;
using BrainMemo.Discovery.Application.Queries.SearchCourses;
using BrainMemo.Discovery.Contracts.Dtos;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;
using BrainMemo.Discovery.Infrastructure.Persistence;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Discovery.UnitTests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Discovery.UnitTests.Queries;

public sealed class DiscoveryQueryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero); // Wednesday

    [Fact]
    public async Task SearchCourses_FiltersByQueryTagAccessStatusSortsAndRecordsHistoryOnlyForAuthenticated()
    {
        await using DiscoveryDbContext db = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository repo = new(db);
        FakeProfileContract profiles = new();
        FakeCourseContract courses = new();
        FixedClock clock = new(Now);

        DiscoveryCourseCardMapper mapper = new(profiles, courses, NullLogger<DiscoveryCourseCardMapper>.Instance);
        SearchCoursesQueryHandler handler = new(repo, mapper, clock, NullLogger<SearchCoursesQueryHandler>.Instance);

        Guid owner1 = UuidV7.NewGuid();
        Guid owner2 = UuidV7.NewGuid();

        CourseEntry c1 = CourseEntry.Create(
            UuidV7.NewGuid(), owner1, "Trần Minh", "DotNet Clean Architecture", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, ["dotnet", "backend"], 1,
            Now.AddHours(-1), Now, publishedChapterCount: 3, firstPublishedAt: Now.AddDays(-2));
        c1.IncrementLearnerCount(Now);
        c1.IncrementLearnerCount(Now);

        CourseEntry c2 = CourseEntry.Create(
            UuidV7.NewGuid(), owner2, "Lê Hoa", "React TypeScript Pro", null, null,
            DiscoveryAccessMode.Private, DiscoveryCourseStatus.Completed, ["react", "frontend"], 1,
            Now.AddHours(-3), Now, publishedChapterCount: 0, firstPublishedAt: null);
        c2.IncrementNominationCount(Now);

        CourseEntry c3 = CourseEntry.Create(
            UuidV7.NewGuid(), owner1, "Trần Minh", "SQL Performance Tuning", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Paused, ["sql", "net"], 1,
            Now.AddHours(-2), Now, publishedChapterCount: 1, firstPublishedAt: Now.AddHours(-6));

        await repo.AddCourseEntryAsync(c1);
        await repo.AddCourseEntryAsync(c2);
        await repo.AddCourseEntryAsync(c3);
        await repo.SaveChangesAsync();

        // 1. Search by owner display name as Guest -> matches c1, c3; does NOT record search history
        Result<DiscoverySearchResultDto> byOwner = await handler.Handle(
            new SearchCoursesQuery("trần minh", null, null, null, "RECENTLY_UPDATED", 1, 10, ViewerUserId: null),
            CancellationToken.None);

        Assert.True(byOwner.IsSuccess);
        Assert.Equal(2, byOwner.Value.Meta.TotalItems);
        Assert.Equal([c1.CourseId, c3.CourseId], byOwner.Value.Items.Select(static x => x.Id).ToArray());
        Assert.Empty(db.SearchHistories);

        // 2. Exact tag filter "net" -> matches ONLY c3 (NOT c1 which has "dotnet")
        Result<DiscoverySearchResultDto> byExactTag = await handler.Handle(
            new SearchCoursesQuery(null, "NET", null, null, null, 1, 10, ViewerUserId: null),
            CancellationToken.None);

        Assert.True(byExactTag.IsSuccess);
        Assert.Single(byExactTag.Value.Items);
        Assert.Equal(c3.CourseId, byExactTag.Value.Items[0].Id);

        // 3. Filter AccessMode=PRIVATE & Status=COMPLETED -> matches ONLY c2
        Result<DiscoverySearchResultDto> byPrivateCompleted = await handler.Handle(
            new SearchCoursesQuery(null, null, "PRIVATE", "COMPLETED", null, 1, 10, ViewerUserId: null),
            CancellationToken.None);

        Assert.True(byPrivateCompleted.IsSuccess);
        Assert.Single(byPrivateCompleted.Value.Items);
        Assert.Equal(c2.CourseId, byPrivateCompleted.Value.Items[0].Id);

        // 4. Sort NEWEST_LAUNCH -> excludes c2 (0 published chapters); c3 launched newer than c1
        Result<DiscoverySearchResultDto> newestLaunch = await handler.Handle(
            new SearchCoursesQuery(null, null, null, null, "NEWEST_LAUNCH", 1, 10, ViewerUserId: null),
            CancellationToken.None);

        Assert.True(newestLaunch.IsSuccess);
        Assert.Equal([c3.CourseId, c1.CourseId], newestLaunch.Value.Items.Select(static x => x.Id).ToArray());

        // 5. Sort MOST_LEARNERS + pagination pageSize=1 & page=2
        Result<DiscoverySearchResultDto> paged = await handler.Handle(
            new SearchCoursesQuery(null, null, null, null, "MOST_LEARNERS", 2, 1, ViewerUserId: null),
            CancellationToken.None);

        Assert.True(paged.IsSuccess);
        Assert.Equal(3, paged.Value.Meta.TotalItems);
        Assert.Equal(3, paged.Value.Meta.TotalPages);
        Assert.Equal(2, paged.Value.Meta.Page);
        Assert.Single(paged.Value.Items);

        // 6. Authenticated search records search history
        Guid userId = UuidV7.NewGuid();
        await handler.Handle(
            new SearchCoursesQuery("DotNet", null, null, null, null, 1, 10, ViewerUserId: userId),
            CancellationToken.None);

        ListSearchHistoryQueryHandler historyHandler = new(repo);
        Result<IReadOnlyList<DiscoverySearchHistoryItemDto>> history = await historyHandler.Handle(
            new ListSearchHistoryQuery(userId),
            CancellationToken.None);

        Assert.True(history.IsSuccess);
        DiscoverySearchHistoryItemDto item = Assert.Single(history.Value);
        Assert.Equal("DotNet", item.QueryText);

        // 7. Invalid filter value returns ValidationFailed
        Result<DiscoverySearchResultDto> invalid = await handler.Handle(
            new SearchCoursesQuery(null, null, "ONLY_ME", null, null, 1, 10, ViewerUserId: null),
            CancellationToken.None);

        Assert.True(invalid.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, invalid.Error.Code);
    }

    [Fact]
    public async Task GetHome_ReturnsRecentlyUpdatedRandomRecommendedAndAuthenticatedInProgress()
    {
        await using DiscoveryDbContext db = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository repo = new(db);
        FakeLearningContract learning = new();
        DiscoveryCourseCardMapper mapper = new(new FakeProfileContract(), new FakeCourseContract(), NullLogger<DiscoveryCourseCardMapper>.Instance);

        Guid userId = UuidV7.NewGuid();
        Guid c1Id = UuidV7.NewGuid();
        Guid c2Id = UuidV7.NewGuid();

        await repo.AddCourseEntryAsync(CourseEntry.Create(
            c1Id, UuidV7.NewGuid(), "A", "Course 1", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, null, 1, Now.AddHours(-2), Now));
        await repo.AddCourseEntryAsync(CourseEntry.Create(
            c2Id, UuidV7.NewGuid(), "B", "Course 2", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, null, 1, Now.AddHours(-1), Now));
        await repo.SaveChangesAsync();

        learning.InProgressByUser[userId] = [c1Id];
        learning.ProgressPercent[(userId, c1Id)] = 65.5;

        GetHomeQueryHandler handler = new(repo, learning, mapper, NullLogger<GetHomeQueryHandler>.Instance);

        // Guest -> empty InProgress
        Result<DiscoveryHomeDto> guestHome = await handler.Handle(new GetHomeQuery(null), CancellationToken.None);
        Assert.True(guestHome.IsSuccess);
        Assert.Equal([c2Id, c1Id], guestHome.Value.RecentlyUpdated.Select(static x => x.Id).ToArray());
        Assert.Equal(2, guestHome.Value.Recommended.Count);
        Assert.Empty(guestHome.Value.InProgress);

        // Authenticated learner -> includes InProgress with ProgressPercent
        Result<DiscoveryHomeDto> userHome = await handler.Handle(new GetHomeQuery(userId), CancellationToken.None);
        Assert.True(userHome.IsSuccess);
        DiscoveryCourseCardDto inProgress = Assert.Single(userHome.Value.InProgress);
        Assert.Equal(c1Id, inProgress.Id);
        Assert.Equal(65.5, inProgress.ProgressPercent);
    }

    [Fact]
    public async Task GetTop10_HandlesWeekMonthAllTimeAndNetNominationsAndExcludesIneligibleCourses()
    {
        await using DiscoveryDbContext db = DiscoveryTestDbFactory.CreateInMemory();
        DiscoveryRepository repo = new(db);
        FixedClock clock = new(Now); // Wed 2026-12-23 -> ISO week starts Mon 2026-12-21
        DiscoveryCourseCardMapper mapper = new(new FakeProfileContract(), new FakeCourseContract(), NullLogger<DiscoveryCourseCardMapper>.Instance);
        GetTop10QueryHandler handler = new(repo, mapper, clock);

        Guid eligible1 = UuidV7.NewGuid();
        Guid eligible2 = UuidV7.NewGuid();
        Guid hiddenCourse = UuidV7.NewGuid(); // has facts, but NOT in dsc_course_entry!

        CourseEntry e1 = CourseEntry.Create(
            eligible1, UuidV7.NewGuid(), "A", "Popular This Week", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, null, 1, Now, Now);
        e1.IncrementLearnerCount(Now);
        e1.IncrementLearnerCount(Now);

        CourseEntry e2 = CourseEntry.Create(
            eligible2, UuidV7.NewGuid(), "B", "Popular Earlier This Month", null, null,
            DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, null, 1, Now.AddDays(-5), Now);
        e2.IncrementLearnerCount(Now);
        e2.IncrementLearnerCount(Now);
        e2.IncrementLearnerCount(Now);

        await repo.AddCourseEntryAsync(e1);
        await repo.AddCourseEntryAsync(e2);
        await repo.SaveChangesAsync();

        // Facts this week for eligible1 (2) & hiddenCourse (3)
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), eligible1, CourseActivityType.EnrollmentNew, null, UuidV7.NewGuid(), Now.AddHours(-2)));
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), eligible1, CourseActivityType.EnrollmentNew, null, UuidV7.NewGuid(), Now.AddHours(-1)));
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), hiddenCourse, CourseActivityType.EnrollmentNew, null, UuidV7.NewGuid(), Now.AddHours(-1)));
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), hiddenCourse, CourseActivityType.EnrollmentNew, null, UuidV7.NewGuid(), Now.AddHours(-1)));

        // Facts earlier this month (2026-12-10, before week start 2026-12-21) for eligible2 (3)
        DateTimeOffset earlierThisMonth = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), eligible2, CourseActivityType.EnrollmentNew, null, UuidV7.NewGuid(), earlierThisMonth));
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), eligible2, CourseActivityType.EnrollmentNew, null, UuidV7.NewGuid(), earlierThisMonth.AddMinutes(1)));
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), eligible2, CourseActivityType.EnrollmentNew, null, UuidV7.NewGuid(), earlierThisMonth.AddMinutes(2)));

        // Net nominations this week: eligible1 (+2 -1 = 1), eligible2 (+1 -1 = 0 -> excluded)
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), eligible1, CourseActivityType.NominationNew, null, UuidV7.NewGuid(), Now.AddHours(-3)));
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), eligible1, CourseActivityType.NominationNew, null, UuidV7.NewGuid(), Now.AddHours(-2)));
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), eligible1, CourseActivityType.NominationWithdrawn, null, UuidV7.NewGuid(), Now.AddHours(-1)));
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), eligible2, CourseActivityType.NominationNew, null, UuidV7.NewGuid(), Now.AddHours(-2)));
        await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(UuidV7.NewGuid(), eligible2, CourseActivityType.NominationWithdrawn, null, UuidV7.NewGuid(), Now.AddHours(-1)));

        // WEEK LEARNERS -> ONLY eligible1 (2); hiddenCourse excluded!
        Result<IReadOnlyList<DiscoveryTop10ItemDto>> weekLearners = await handler.Handle(
            new GetTop10Query("LEARNERS", "WEEK", null), CancellationToken.None);
        Assert.True(weekLearners.IsSuccess);
        DiscoveryTop10ItemDto topWeek = Assert.Single(weekLearners.Value);
        Assert.Equal(1, topWeek.Rank);
        Assert.Equal(2, topWeek.Count);
        Assert.Equal(eligible1, topWeek.Course.Id);

        // MONTH LEARNERS -> eligible2 (3) rank 1, eligible1 (2) rank 2
        Result<IReadOnlyList<DiscoveryTop10ItemDto>> monthLearners = await handler.Handle(
            new GetTop10Query("LEARNERS", "MONTH", null), CancellationToken.None);
        Assert.True(monthLearners.IsSuccess);
        Assert.Equal(2, monthLearners.Value.Count);
        Assert.Equal(eligible2, monthLearners.Value[0].Course.Id);
        Assert.Equal(3, monthLearners.Value[0].Count);
        Assert.Equal(eligible1, monthLearners.Value[1].Course.Id);
        Assert.Equal(2, monthLearners.Value[1].Count);

        // ALL_TIME LEARNERS -> eligible2 (3), eligible1 (2)
        Result<IReadOnlyList<DiscoveryTop10ItemDto>> allTime = await handler.Handle(
            new GetTop10Query("LEARNERS", "ALL_TIME", null), CancellationToken.None);
        Assert.True(allTime.IsSuccess);
        Assert.Equal([eligible2, eligible1], allTime.Value.Select(static x => x.Course.Id).ToArray());

        // WEEK NOMINATIONS -> net positive ONLY eligible1 (1)
        Result<IReadOnlyList<DiscoveryTop10ItemDto>> weekNoms = await handler.Handle(
            new GetTop10Query("NOMINATIONS", "WEEK", null), CancellationToken.None);
        Assert.True(weekNoms.IsSuccess);
        DiscoveryTop10ItemDto topNom = Assert.Single(weekNoms.Value);
        Assert.Equal(eligible1, topNom.Course.Id);
        Assert.Equal(1, topNom.Count);

        // Invalid metric -> ValidationFailed
        Result<IReadOnlyList<DiscoveryTop10ItemDto>> badMetric = await handler.Handle(
            new GetTop10Query("REVENUE", "WEEK", null), CancellationToken.None);
        Assert.True(badMetric.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, badMetric.Error.Code);
    }
}
