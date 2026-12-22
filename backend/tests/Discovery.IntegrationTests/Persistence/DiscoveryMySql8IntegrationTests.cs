using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Domain.Enums;
using BrainMemo.Discovery.Infrastructure.Persistence;
using BrainMemo.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Xunit;

namespace Discovery.IntegrationTests.Persistence;

/// <summary>
/// Live MySQL 8 integration tests verifying EF Core <c>InitialDiscovery</c> migration, unique constraints,
/// JSON tag search, sorting, Top 10 window aggregation, and search history on real MySQL 8.
/// Never fakes PASS when MySQL 8 is unavailable.
/// </summary>
[Trait("Category", "RequiresDocker")]
public sealed class DiscoveryMySql8IntegrationTests
{
    [Fact]
    public async Task InitialDiscoveryMigration_AppliesCleanlyOnMySql8AndSupportsFullQueryAndIdempotencyFlow()
    {
        string? adminConn = Environment.GetEnvironmentVariable("BRAINMEMO_TEST_MYSQL_CONNECTION");
        Assert.False(
            string.IsNullOrWhiteSpace(adminConn),
            "BLOCKED: Set BRAINMEMO_TEST_MYSQL_CONNECTION (or start Docker MySQL 8) to run live MySQL 8 Discovery integration test.");

        string dbName = $"bm_dsc_test_{Guid.NewGuid():N}"[..30];
        await using (MySqlConnection admin = new(adminConn))
        {
            await admin.OpenAsync();
            await using MySqlCommand createCmd = admin.CreateCommand();
            createCmd.CommandText = $"CREATE DATABASE `{dbName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;";
            await createCmd.ExecuteNonQueryAsync();
        }

        try
        {
            MySqlConnectionStringBuilder csb = new(adminConn) { Database = dbName };
            DbContextOptions<DiscoveryDbContext> opts = new DbContextOptionsBuilder<DiscoveryDbContext>()
                .UseMySql(csb.ConnectionString, DiscoveryDbContext.DefaultMySqlServerVersion)
                .Options;

            await using DiscoveryDbContext db = new(opts);
            await db.Database.MigrateAsync();

            DiscoveryRepository repo = new(db);
            DateTimeOffset now = DateTimeOffset.UtcNow;
            Guid ownerId = UuidV7.NewGuid();
            Guid userId = UuidV7.NewGuid();
            Guid c1Id = UuidV7.NewGuid();
            Guid c2Id = UuidV7.NewGuid();

            CourseEntry c1 = CourseEntry.Create(
                c1Id, ownerId, "Nguyễn An", "Kiến trúc Modular Monolith", "Mô tả chi tiết", null,
                DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, ["dotnet", "mysql"], 1,
                now.AddMinutes(-10), now, publishedChapterCount: 2, firstPublishedAt: now.AddHours(-2));
            c1.IncrementLearnerCount(now);
            c1.IncrementLearnerCount(now);

            CourseEntry c2 = CourseEntry.Create(
                c2Id, ownerId, "Nguyễn An", "Lập trình Frontend React", "Mô tả 2", null,
                DiscoveryAccessMode.Private, DiscoveryCourseStatus.Completed, ["react"], 1,
                now.AddMinutes(-20), now, publishedChapterCount: 0, firstPublishedAt: null);

            await repo.AddCourseEntryAsync(c1);
            await repo.AddCourseEntryAsync(c2);
            await repo.SaveChangesAsync();

            // Verify MySQL 8 unique index uk_dsc_fact_source_event prevents duplicate facts
            Guid sharedEventId = UuidV7.NewGuid();
            Assert.True(await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(
                UuidV7.NewGuid(), c1Id, CourseActivityType.EnrollmentNew, userId, sharedEventId, now.AddMinutes(-5))));
            Assert.False(await repo.TryInsertActivityFactAsync(CourseActivityFact.Create(
                UuidV7.NewGuid(), c1Id, CourseActivityType.EnrollmentNew, userId, sharedEventId, now.AddMinutes(-5))));

            // Verify Search + Tag + Sort on real MySQL 8 (both PUBLIC and PRIVATE)
            (IReadOnlyList<CourseEntry> items, long total) = await repo.SearchCoursesAsync(
                new DiscoverySearchCriteria("Modular", "dotnet", DiscoveryAccessMode.Public, DiscoveryCourseStatus.Updating, DiscoverySortOption.NewestLaunch, 1, 10));

            Assert.Equal(1, total);
            Assert.Equal(c1Id, Assert.Single(items).CourseId);

            (IReadOnlyList<CourseEntry> privateItems, long privateTotal) = await repo.SearchCoursesAsync(
                new DiscoverySearchCriteria("React", "react", DiscoveryAccessMode.Private, DiscoveryCourseStatus.Completed, DiscoverySortOption.RecentlyUpdated, 1, 10));

            Assert.Equal(1, privateTotal);
            Assert.Equal(c2Id, Assert.Single(privateItems).CourseId);

            // Verify Top 10 WEEK on real MySQL 8
            IReadOnlyList<Top10CourseCount> topWeek = await repo.GetTop10Async(
                DiscoveryTop10Metric.Learners, DiscoveryTop10Window.Week, now, 10);

            Top10CourseCount rank1 = Assert.Single(topWeek);
            Assert.Equal(c1Id, rank1.Course.CourseId);
            Assert.Equal(1, rank1.Count);

            // Verify Search History on real MySQL 8
            await repo.AddSearchHistoryAsync(SearchHistoryEntry.Create(UuidV7.NewGuid(), userId, "Modular", now));
            await repo.SaveChangesAsync();

            IReadOnlyList<SearchHistoryEntry> history = await repo.ListSearchHistoryAsync(userId, 10);
            Assert.Equal("Modular", Assert.Single(history).QueryText);
        }
        finally
        {
            await using MySqlConnection admin = new(adminConn);
            await admin.OpenAsync();
            await using MySqlCommand dropCmd = admin.CreateCommand();
            dropCmd.CommandText = $"DROP DATABASE IF EXISTS `{dbName}`;";
            await dropCmd.ExecuteNonQueryAsync();
        }
    }
}
