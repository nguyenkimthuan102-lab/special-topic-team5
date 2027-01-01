using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BrainMemo.AI.Application.Services;
using BrainMemo.AI.Domain.Entities;
using BrainMemo.AI.Domain.Enums;
using BrainMemo.AI.Infrastructure.Persistence;
using BrainMemo.Course.Contracts;
using BrainMemo.Course.Contracts.Dtos;
using BrainMemo.Course.Contracts.Enums;
using BrainMemo.Discovery.Infrastructure.Persistence;
using BrainMemo.Identity.Contracts;
using BrainMemo.Learning.Contracts.Events;
using BrainMemo.Learning.Infrastructure.Persistence;
using BrainMemo.Moderation.Contracts.Enums;
using BrainMemo.Moderation.Infrastructure.Persistence;
using BrainMemo.Notification.Infrastructure.Persistence;
using BrainMemo.Profile.Contracts;
using BrainMemo.Profile.Contracts.Dtos;
using BrainMemo.SharedKernel.Pagination;
using BrainMemo.SharedKernel.Results;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Xunit;
using Xunit.Abstractions;

namespace WebApi.Tests.Moderation;

/// <summary>
/// Full deployment validation against REAL MySQL 8 and REAL Docker PhoBERT AI Service.
/// Executes only when <c>PHOBERT_DOCKER_MYSQL_CONN</c>, <c>PHOBERT_DOCKER_BASE_URL</c>, and
/// <c>PHOBERT_DOCKER_API_KEY</c> are configured, keeping default CI runs fast and isolated.
/// </summary>
public sealed class CommentModerationDockerMySqlE2ETests(ITestOutputHelper output)
{
    private const string TestSigningKey = "brainmemo-docker-mysql-val-signing-key-2026-32b";

    private static readonly Guid CourseId = Guid.Parse("01960000-0000-7000-8000-500000000001");
    private static readonly Guid InstructorId = Guid.Parse("01960000-0000-7000-8000-500000000002");
    private static readonly Guid LearnerId = Guid.Parse("01960000-0000-7000-8000-500000000003");
    private static readonly Guid AdminId = Guid.Parse("01960000-0000-7000-8000-500000000004");

    [Fact]
    [Trait("Category", "LiveDockerMySql")]
    public async Task LiveDockerAndMySql8_FullDeploymentValidation()
    {
        string? mysqlConn = Environment.GetEnvironmentVariable("PHOBERT_DOCKER_MYSQL_CONN");
        string? dockerAiUrl = Environment.GetEnvironmentVariable("PHOBERT_DOCKER_BASE_URL");
        string? dockerAiKey = Environment.GetEnvironmentVariable("PHOBERT_DOCKER_API_KEY");

        if (string.IsNullOrWhiteSpace(mysqlConn)
            || string.IsNullOrWhiteSpace(dockerAiUrl)
            || string.IsNullOrWhiteSpace(dockerAiKey))
        {
            output.WriteLine("Skipped LiveDockerMySql test: environment variables not configured.");
            return;
        }

        // ---------------------------------------------------------------------
        // PART A: Real MySQL 8 Migration & Schema Verification (AiDbContext)
        // ---------------------------------------------------------------------
        DbContextOptions<AiDbContext> aiOptions = new DbContextOptionsBuilder<AiDbContext>()
            .UseMySql(mysqlConn, AiDbContext.DefaultMySqlServerVersion)
            .Options;

        await using (AiDbContext aiDb = new(aiOptions))
        {
            string[] allMigrations = aiDb.Database.GetMigrations().ToArray();
            output.WriteLine($"AiDbContext discovered migrations: {string.Join(", ", allMigrations)}");
            Assert.Contains("20261118000002_InitialAi", allMigrations);
            Assert.Contains("20261119000001_AddAiModerationScanLog", allMigrations);
            Assert.False(aiDb.Database.HasPendingModelChanges());

            await aiDb.Database.MigrateAsync();

            string[] applied = (await aiDb.Database.GetAppliedMigrationsAsync()).ToArray();
            output.WriteLine($"AiDbContext applied migrations on MySQL 8: {string.Join(", ", applied)}");
            Assert.Contains("20261118000002_InitialAi", applied);
            Assert.Contains("20261119000001_AddAiModerationScanLog", applied);

            // Verify MySQL 8 UNIQUE constraint uk_ai_scan_source_event at DB level
            Guid duplicateEventId = Guid.NewGuid();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            aiDb.ModerationScanLogs.Add(AiModerationScanLog.CreatePending(
                Guid.NewGuid(), duplicateEventId, AiModerationScanType.Comment, Guid.NewGuid(), CourseId, LearnerId, "first", now));
            await aiDb.SaveChangesAsync();

            aiDb.ModerationScanLogs.Add(AiModerationScanLog.CreatePending(
                Guid.NewGuid(), duplicateEventId, AiModerationScanType.Comment, Guid.NewGuid(), CourseId, LearnerId, "second", now));
            await Assert.ThrowsAsync<DbUpdateException>(() => aiDb.SaveChangesAsync());
            aiDb.ChangeTracker.Clear();

            // Clean up synthetic DB constraint probe row before live E2E
            AiModerationScanLog? probeRow = await aiDb.ModerationScanLogs.FirstOrDefaultAsync(x => x.SourceEventId == duplicateEventId);
            if (probeRow is not null)
            {
                aiDb.ModerationScanLogs.Remove(probeRow);
                await aiDb.SaveChangesAsync();
            }
        }

        // Provision Learning and Moderation tables in the SAME isolated MySQL 8 validation database
        // (AiDbContext uses real MigrateAsync() above; Learning's pre-existing InitialLearning migration
        // on origin/dev lags behind Comment's newer block_id/title/is_resolved columns, so we create
        // Learning & Moderation test tables from their current EF model scripts without modifying those modules.)
        DbContextOptions<LearningDbContext> lrnOptions = new DbContextOptionsBuilder<LearningDbContext>()
            .UseMySql(mysqlConn, LearningDbContext.DefaultMySqlServerVersion)
            .Options;
        await using (LearningDbContext lrnDb = new(lrnOptions))
        {
            string lrnCreateScript = lrnDb.Database.GenerateCreateScript();
            await lrnDb.Database.ExecuteSqlRawAsync(lrnCreateScript);
        }

        DbContextOptions<ModerationDbContext> modOptions = new DbContextOptionsBuilder<ModerationDbContext>()
            .UseMySql(mysqlConn, ModerationDbContext.DefaultMySqlServerVersion)
            .Options;
        await using (ModerationDbContext modDb = new(modOptions))
        {
            // ModerationDbContext has no EF migration files on origin/dev; create its 4 mod_* tables in the isolated DB.
            string modCreateScript = modDb.Database.GenerateCreateScript();
            await modDb.Database.ExecuteSqlRawAsync(modCreateScript);
        }

        // ---------------------------------------------------------------------
        // PART B: Live E2E — Comment API -> Backend -> Docker PhoBERT -> MySQL 8 -> Admin Review
        // ---------------------------------------------------------------------
        await using DockerMySqlFactory factory = new(mysqlConn, dockerAiUrl, dockerAiKey, maxRetries: 1, timeoutSeconds: 15);
        using HttpClient anonClient = factory.CreateClient();
        using HttpClient learnerClient = CreateAuthClient(factory, LearnerId, "LEARNER");
        using HttpClient adminClient = CreateAuthClient(factory, AdminId, "ADMIN");

        // 0. Readiness check hitting real Docker container
        HttpResponseMessage readyResp = await anonClient.GetAsync("/health/ready");
        string readyBody = await readyResp.Content.ReadAsStringAsync();
        output.WriteLine($"[DOCKER READY] HTTP {(int)readyResp.StatusCode}: {readyBody}");
        Assert.Equal(HttpStatusCode.OK, readyResp.StatusCode);
        Assert.Contains("phobert-v2-mod-0.3.1-dual-sarcasm", readyBody, StringComparison.Ordinal);
        Assert.DoesNotContain(dockerAiKey, readyBody, StringComparison.Ordinal);

        // Auth guard check
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/v1/admin/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await learnerClient.GetAsync("/api/v1/admin/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await learnerClient.GetAsync("/api/v1/admin/ai/moderation-scans")).StatusCode);

        // 1. Clean comment
        Guid cleanId = await PostCommentAsync(learnerClient, "Bài giảng này rất hay và chi tiết, cảm ơn giảng viên nhiều ạ!");
        using (JsonDocument scan = await GetScanAsync(adminClient, cleanId))
        {
            output.WriteLine($"[MYSQL+DOCKER CLEAN] {scan.RootElement}");
            Assert.Equal("COMPLETED", scan.RootElement.GetProperty("status").GetString());
            Assert.Equal("KEEP", scan.RootElement.GetProperty("recommendedAction").GetString());
            Assert.False(scan.RootElement.GetProperty("flagged").GetBoolean());
            Assert.Equal(JsonValueKind.Null, scan.RootElement.GetProperty("moderationReportId").ValueKind);
        }

        // 2. Offensive comment
        Guid offensiveId = await PostCommentAsync(learnerClient, "Giảng bài như cc vậy, phí tiền mua khóa học.");
        Guid offensiveReportId;
        using (JsonDocument scan = await GetScanAsync(adminClient, offensiveId))
        {
            output.WriteLine($"[MYSQL+DOCKER OFFENSIVE] {scan.RootElement}");
            Assert.Equal("COMPLETED", scan.RootElement.GetProperty("status").GetString());
            Assert.Equal("REPORT_ADMIN", scan.RootElement.GetProperty("recommendedAction").GetString());
            Assert.True(scan.RootElement.GetProperty("flagged").GetBoolean());
            offensiveReportId = scan.RootElement.GetProperty("moderationReportId").GetGuid();
        }

        // 3. Hate comment (AUTO_HIDE_NO_ADMIN advisory -> MUST NOT auto-delete comment!)
        Guid hateId = await PostCommentAsync(learnerClient, "Địt mẹ thằng óc chó này, cút khỏi lớp đi!");
        Guid hateReportId;
        using (JsonDocument scan = await GetScanAsync(adminClient, hateId))
        {
            output.WriteLine($"[MYSQL+DOCKER HATE] {scan.RootElement}");
            Assert.Equal("COMPLETED", scan.RootElement.GetProperty("status").GetString());
            Assert.Equal("AUTO_HIDE_NO_ADMIN", scan.RootElement.GetProperty("recommendedAction").GetString());
            Assert.True(scan.RootElement.GetProperty("flagged").GetBoolean());
            hateReportId = scan.RootElement.GetProperty("moderationReportId").GetGuid();
        }

        // 4. Sarcasm comment
        Guid sarcasmId = await PostCommentAsync(learnerClient, "dễ thế mà cũng kêu");
        Guid sarcasmReportId;
        using (JsonDocument scan = await GetScanAsync(adminClient, sarcasmId))
        {
            output.WriteLine($"[MYSQL+DOCKER SARCASM] {scan.RootElement}");
            Assert.Equal("COMPLETED", scan.RootElement.GetProperty("status").GetString());
            Assert.Equal("REPORT_ADMIN", scan.RootElement.GetProperty("recommendedAction").GetString());
            Assert.True(scan.RootElement.GetProperty("attitudeFlag").GetBoolean());
            Assert.True(scan.RootElement.GetProperty("flagged").GetBoolean());
            sarcasmReportId = scan.RootElement.GetProperty("moderationReportId").GetGuid();
        }

        // Verify HATE comment is STILL NOT auto-deleted in MySQL before Admin decision!
        await using (LearningDbContext verifyLrn = new(lrnOptions))
        {
            var hateComment = await verifyLrn.Comments.AsNoTracking().SingleAsync(c => c.Id == hateId);
            Assert.False(hateComment.IsDeleted);
        }

        // 5. Duplicate event (both same EventId AND new EventId with identical TargetId+Content) against REAL MySQL 8
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            ICommentModerationService modSvc = scope.ServiceProvider.GetRequiredService<ICommentModerationService>();
            AiDbContext scopedAi = scope.ServiceProvider.GetRequiredService<AiDbContext>();
            AiModerationScanLog existingHateScan = await scopedAi.ModerationScanLogs.AsNoTracking().SingleAsync(x => x.TargetId == hateId);

            // Replay exact same EventId
            AiModerationScanLog? replay1 = await modSvc.ModerateCommentCreatedAsync(new CommentCreated(
                existingHateScan.SourceEventId, DateTimeOffset.UtcNow, hateId, CourseId, null, LearnerId, null, existingHateScan.ContentSnapshot));
            Assert.NotNull(replay1);
            Assert.Equal(existingHateScan.Id, replay1.Id);

            // Replay with new EventId but same TargetId + ContentSnapshot
            AiModerationScanLog? replay2 = await modSvc.ModerateCommentCreatedAsync(new CommentCreated(
                Guid.NewGuid(), DateTimeOffset.UtcNow, hateId, CourseId, null, LearnerId, null, existingHateScan.ContentSnapshot));
            Assert.NotNull(replay2);
            Assert.Equal(existingHateScan.Id, replay2.Id);
        }

        // 6. Admin ACCEPTED + COMMENT_DELETE on Hate report -> soft-deletes in MySQL 8 + writes Sanction & AuditLog
        HttpResponseMessage acceptResp = await adminClient.PostAsJsonAsync(
            $"/api/v1/admin/reports/{hateReportId}/resolve",
            new
            {
                decision = "ACCEPTED",
                reason = "Xác nhận ngôn từ xúc phạm nặng theo kiểm duyệt AI PhoBERT.",
                sanctions = new[]
                {
                    new
                    {
                        sanctionType = "COMMENT_DELETE",
                        targetId = hateId,
                        reason = "Xóa bình luận xúc phạm nặng",
                    }
                }
            });
        Assert.Equal(HttpStatusCode.OK, acceptResp.StatusCode);

        // 7. Admin REJECTED on Sarcasm report -> keeps comment visible in MySQL 8 + writes AuditLog
        HttpResponseMessage rejectResp = await adminClient.PostAsJsonAsync(
            $"/api/v1/admin/reports/{sarcasmReportId}/resolve",
            new
            {
                decision = "REJECTED",
                reason = "Admin kiểm tra ngữ cảnh và quyết định giữ lại bình luận.",
            });
        Assert.Equal(HttpStatusCode.OK, rejectResp.StatusCode);

        // 8. Invalid API key against REAL Docker container -> 401 FAILED, 0 retries, comment preserved in MySQL 8
        Guid wrongKeyCommentId;
        await using (DockerMySqlFactory badKeyFactory = new(mysqlConn, dockerAiUrl, "wrong-docker-key", maxRetries: 2, timeoutSeconds: 10))
        {
            using HttpClient badLearner = CreateAuthClient(badKeyFactory, LearnerId, "LEARNER");
            using HttpClient badAdmin = CreateAuthClient(badKeyFactory, AdminId, "ADMIN");

            wrongKeyCommentId = await PostCommentAsync(badLearner, "Bình luận test sai API key với Docker AI Service");
            using JsonDocument badScan = await GetScanAsync(badAdmin, wrongKeyCommentId);
            output.WriteLine($"[MYSQL+DOCKER WRONG KEY] {badScan.RootElement}");
            Assert.Equal("FAILED", badScan.RootElement.GetProperty("status").GetString());
            Assert.Equal("Unauthorized", badScan.RootElement.GetProperty("failureKind").GetString());
            Assert.Equal(1, badScan.RootElement.GetProperty("attemptCount").GetInt32());
            Assert.Equal(JsonValueKind.Null, badScan.RootElement.GetProperty("recommendedAction").ValueKind);
        }

        // 9. AI Service unavailable -> comment preserved in MySQL 8, PENDING_RETRY, never safe
        Guid downCommentId;
        int deadPort = GetFreePort();
        await using (DockerMySqlFactory downFactory = new(mysqlConn, $"http://127.0.0.1:{deadPort}", dockerAiKey, maxRetries: 0, timeoutSeconds: 5))
        {
            using HttpClient downLearner = CreateAuthClient(downFactory, LearnerId, "LEARNER");
            using HttpClient downAdmin = CreateAuthClient(downFactory, AdminId, "ADMIN");

            downCommentId = await PostCommentAsync(downLearner, "Bình luận test khi AI Service không truy cập được");
            using JsonDocument downScan = await GetScanAsync(downAdmin, downCommentId);
            output.WriteLine($"[MYSQL+DOCKER UNAVAILABLE] {downScan.RootElement}");
            Assert.Equal("PENDING_RETRY", downScan.RootElement.GetProperty("status").GetString());
            Assert.Equal("NetworkError", downScan.RootElement.GetProperty("failureKind").GetString());
            Assert.Equal(JsonValueKind.Null, downScan.RootElement.GetProperty("recommendedAction").ValueKind);
        }

        // 10. Timeout -> comment preserved in MySQL 8, PENDING_RETRY (Timeout), never safe
        Guid timeoutCommentId;
        await using (SlowLoopbackServer slowAi = new())
        await using (DockerMySqlFactory timeoutFactory = new(mysqlConn, slowAi.BaseUrl, dockerAiKey, maxRetries: 0, timeoutSeconds: 1))
        {
            using HttpClient slowLearner = CreateAuthClient(timeoutFactory, LearnerId, "LEARNER");
            using HttpClient slowAdmin = CreateAuthClient(timeoutFactory, AdminId, "ADMIN");

            timeoutCommentId = await PostCommentAsync(slowLearner, "Bình luận test timeout với MySQL thật");
            using JsonDocument slowScan = await GetScanAsync(slowAdmin, timeoutCommentId);
            output.WriteLine($"[MYSQL+DOCKER TIMEOUT] {slowScan.RootElement}");
            Assert.Equal("PENDING_RETRY", slowScan.RootElement.GetProperty("status").GetString());
            Assert.Equal("Timeout", slowScan.RootElement.GetProperty("failureKind").GetString());
            Assert.Equal(JsonValueKind.Null, slowScan.RootElement.GetProperty("recommendedAction").ValueKind);
        }

        // ---------------------------------------------------------------------
        // PART C: Direct SQL / EF Verification of Real MySQL 8 State
        // ---------------------------------------------------------------------
        await using (LearningDbContext lrnVerify = new(lrnOptions))
        {
            Assert.Equal(7, await lrnVerify.Comments.CountAsync());
            Assert.True((await lrnVerify.Comments.SingleAsync(c => c.Id == hateId)).IsDeleted);
            Assert.False((await lrnVerify.Comments.SingleAsync(c => c.Id == sarcasmId)).IsDeleted);
            Assert.False((await lrnVerify.Comments.SingleAsync(c => c.Id == cleanId)).IsDeleted);
            Assert.False((await lrnVerify.Comments.SingleAsync(c => c.Id == wrongKeyCommentId)).IsDeleted);
            Assert.False((await lrnVerify.Comments.SingleAsync(c => c.Id == downCommentId)).IsDeleted);
            Assert.False((await lrnVerify.Comments.SingleAsync(c => c.Id == timeoutCommentId)).IsDeleted);
        }

        await using (AiDbContext aiVerify = new(aiOptions))
        {
            Assert.Equal(7, await aiVerify.ModerationScanLogs.CountAsync());
            Assert.Equal(4, await aiVerify.ModerationScanLogs.CountAsync(x => x.Status == AiModerationScanStatus.Completed));
            Assert.Equal(2, await aiVerify.ModerationScanLogs.CountAsync(x => x.Status == AiModerationScanStatus.PendingRetry));
            Assert.Equal(1, await aiVerify.ModerationScanLogs.CountAsync(x => x.Status == AiModerationScanStatus.Failed));
            // Critical security invariant: NO non-completed scan may ever have RecommendedAction == KEEP
            Assert.Equal(0, await aiVerify.ModerationScanLogs.CountAsync(x => x.Status != AiModerationScanStatus.Completed && x.RecommendedAction != null));
        }

        await using (ModerationDbContext modVerify = new(modOptions))
        {
            Assert.Equal(3, await modVerify.Reports.CountAsync()); // offensive, hate, sarcasm (NO duplicate!)
            Assert.Equal(ReportStatus.Pending, (await modVerify.Reports.SingleAsync(r => r.Id == offensiveReportId)).Status);
            Assert.Equal(ReportStatus.Accepted, (await modVerify.Reports.SingleAsync(r => r.Id == hateReportId)).Status);
            Assert.Equal(ReportStatus.Rejected, (await modVerify.Reports.SingleAsync(r => r.Id == sarcasmReportId)).Status);
            Assert.Equal(1, await modVerify.Sanctions.CountAsync(s => s.SanctionType == SanctionType.CommentDelete && s.TargetId == hateId));
            Assert.True(await modVerify.AuditLogs.CountAsync() >= 3);
        }
    }

    private static async Task<Guid> PostCommentAsync(HttpClient client, string content)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(
            $"/api/v1/courses/{CourseId}/comments",
            new { content });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<JsonDocument> GetScanAsync(HttpClient adminClient, Guid commentId)
    {
        HttpResponseMessage resp = await adminClient.GetAsync($"/api/v1/admin/ai/moderation-scans/comments/{commentId}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
    }

    private static HttpClient CreateAuthClient(WebApplicationFactory<Program> factory, Guid userId, string role)
    {
        HttpClient client = factory.CreateClient();
        SymmetricSecurityKey key = new(Encoding.UTF8.GetBytes(TestSigningKey));
        SigningCredentials creds = new(key, SecurityAlgorithms.HmacSha256);
        JwtSecurityToken token = new(
            issuer: "brainmemo-api",
            audience: "brainmemo-web",
            claims:
            [
                new Claim("sub", userId.ToString("D")),
                new Claim("role", role),
                new Claim("account_status", "ACTIVE"),
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: creds);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    private static int GetFreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class DockerMySqlFactory(
        string mysqlConnectionString,
        string phoBertBaseUrl,
        string phoBertApiKey,
        int maxRetries,
        int timeoutSeconds) : WebApplicationFactory<Program>
    {
        private readonly string _memSuffix = Guid.NewGuid().ToString("N");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Default", mysqlConnectionString);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = mysqlConnectionString,
                    ["Jwt:Issuer"] = "brainmemo-api",
                    ["Jwt:Audience"] = "brainmemo-web",
                    ["Jwt:SigningKey"] = TestSigningKey,
                    ["Cors:AllowedOrigins"] = "http://localhost:5173",
                    ["Outbox:Enabled"] = "false",
                    ["Notification:RetryWorkerEnabled"] = "false",
                    ["AiModeration:Enabled"] = "true",
                    ["AiModeration:RetryWorkerEnabled"] = "false",
                    ["AiModeration:MaxScanAttempts"] = "3",
                    ["AiModeration:RetryBaseDelaySeconds"] = "10",
                    ["PhoBert:Enabled"] = "true",
                    ["PhoBert:BaseUrl"] = phoBertBaseUrl,
                    ["PhoBert:InternalApiKey"] = phoBertApiKey,
                    ["PhoBert:TimeoutSeconds"] = timeoutSeconds.ToString(),
                    ["PhoBert:MaxRetries"] = maxRetries.ToString(),
                    ["PhoBert:RetryBaseDelayMs"] = "10",
                });
            });

            builder.ConfigureServices(services =>
            {
                // Explicitly bind LearningDbContext, AiDbContext, and ModerationDbContext to the isolated
                // MySQL 8 validation database (brainmemo_phobert_val) so brainmemo_lms is never touched.
                ReplaceWithMySql<LearningDbContext>(services, mysqlConnectionString, LearningDbContext.DefaultMySqlServerVersion);
                ReplaceWithMySql<AiDbContext>(services, mysqlConnectionString, AiDbContext.DefaultMySqlServerVersion);
                ReplaceWithMySql<ModerationDbContext>(services, mysqlConnectionString, ModerationDbContext.DefaultMySqlServerVersion);

                // Isolate unrelated Discovery & Notification event listeners so they don't need unrelated module tables in the validation DB.
                ReplaceWithInMemory<DiscoveryDbContext>(services, $"val_dsc_{_memSuffix}");
                ReplaceWithInMemory<NotificationDbContext>(services, $"val_ntf_{_memSuffix}");

                services.RemoveAll<ICourseContract>();
                services.AddScoped<ICourseContract>(_ => new StubCourseContract());

                services.RemoveAll<IIdentityContract>();
                services.AddScoped<IIdentityContract>(_ => new StubIdentityContract());

                services.RemoveAll<IProfileContract>();
                services.AddScoped<IProfileContract>(_ => new StubProfileContract());
            });
        }

        private static void ReplaceWithMySql<TContext>(
            IServiceCollection services,
            string connectionString,
            MySqlServerVersion serverVersion)
            where TContext : DbContext
        {
            RemoveDbContext<TContext>(services);
            services.AddDbContext<TContext>(options => options.UseMySql(connectionString, serverVersion));
        }

        private static void ReplaceWithInMemory<TContext>(IServiceCollection services, string dbName)
            where TContext : DbContext
        {
            RemoveDbContext<TContext>(services);
            services.AddDbContext<TContext>(options => options.UseInMemoryDatabase(dbName));
        }

        private static void RemoveDbContext<TContext>(IServiceCollection services)
            where TContext : DbContext
        {
            ServiceDescriptor[] descriptors = services
                .Where(d => d.ServiceType == typeof(DbContextOptions<TContext>)
                    || d.ServiceType == typeof(TContext)
                    || d.ServiceType.FullName?.Contains($"IDbContextOptionsConfiguration`1[[{typeof(TContext).FullName}", StringComparison.Ordinal) == true)
                .ToArray();
            foreach (ServiceDescriptor d in descriptors)
            {
                services.Remove(d);
            }
        }
    }

    private sealed class StubCourseContract : ICourseContract
    {
        public Result<CourseAccessDto> GetCourseAccess(Guid courseId, Guid? viewerUserId, AccessPurpose purpose = AccessPurpose.Normal) =>
            Result.Success(new CourseAccessDto(true, "ACTIVE", "PUBLIC", InstructorId, viewerUserId == InstructorId, "ACTIVE", true, true, true, "OK"));
        public Result<ChapterAccessResult> CheckChapterAccess(Guid courseId, Guid chapterId, Guid? viewerUserId) =>
            Result.Success(new ChapterAccessResult(true, true, "OK"));
        public Result<IReadOnlyList<CourseSummaryDto>> GetCourseSummaries(IReadOnlyList<Guid> courseIds, Guid? viewerUserId) =>
            Result.Success<IReadOnlyList<CourseSummaryDto>>([]);
        public Result<Page<CourseSummaryDto>> ListUserCourses(Guid userId, UserCourseRelation relation, CourseAudience audience, Guid? afterId, int limit) =>
            Result.Success(new Page<CourseSummaryDto>([], null, false));
        public Result<BrainMemo.Course.Contracts.Dtos.ReportTargetDto> ResolveReportTarget(Guid courseId, Guid reporterUserId) =>
            Result.Success(new BrainMemo.Course.Contracts.Dtos.ReportTargetDto(courseId, "Test Course", InstructorId, "PUBLIC", true));
        public Result HideCourse(Guid courseId, Guid sanctionId, Guid actorAdminId) => Result.Success();
        public Result RestoreCourse(Guid courseId, Guid sanctionId, ActorKind actor) => Result.Success();
        public Result<string> PermanentlyDeleteCourse(Guid courseId, Guid actorAdminId) => Result.Success("Test Course");
        public Result<Page<Guid>> ListActiveLearnerIds(Guid courseId, Guid? afterId, int limit) => Result.Success(new Page<Guid>([], null, false));
        public Result<Page<CourseSnapshotDto>> ListCourseSnapshots(Guid? afterId, int limit) => Result.Success(new Page<CourseSnapshotDto>([], null, false));
        public Result<Page<EnrollmentFactDto>> ListEnrollmentFacts(DateTimeOffset? after, int limit) => Result.Success(new Page<EnrollmentFactDto>([], null, false));
        public Result<Page<NominationFactDto>> ListNominationFacts(DateTimeOffset? after, int limit) => Result.Success(new Page<NominationFactDto>([], null, false));
    }

    private sealed class StubIdentityContract : IIdentityContract
    {
        public Task<Result<AccountStatusDto>> GetAccountStatus(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(new AccountStatusDto("ACTIVE", null, null, true)));
        public Task<Result<bool>> IsAdmin(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(userId == AdminId));
        public Task<Result<bool>> IsLastAdmin(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(false));
        public Task<Result<IReadOnlyList<UserSummaryDto>>> GetUserSummary(IReadOnlyList<Guid> userIds, CancellationToken ct = default) =>
            Task.FromResult(Result.Success<IReadOnlyList<UserSummaryDto>>([]));
        public Task<Result<Page<Guid>>> ListActiveUserIds(Guid? afterId, int limit, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(new Page<Guid>([], null, false)));
        public Task<Result<Guid?>> FindUserIdByEmail(string email, CancellationToken ct = default) =>
            Task.FromResult(Result.Success<Guid?>(null));
        public Task<Result> LockAccount(Guid userId, LockType type, DateTimeOffset? until, string reason, Guid sanctionId, Guid actorAdminId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success());
        public Task<Result> UnlockAccount(Guid userId, string reason, Guid actorAdminId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success());
    }

    private sealed class StubProfileContract : IProfileContract
    {
        public Task<Result<PublicProfileDto>> GetPublicProfile(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(new PublicProfileDto(userId, $"User-{userId.ToString()[..6]}", null, null, DateTimeOffset.UtcNow, true)));
        public Task<Result<IReadOnlyList<DisplayInfoDto>>> GetDisplayInfo(IReadOnlyList<Guid> userIds, CancellationToken ct = default) =>
            Task.FromResult(Result.Success<IReadOnlyList<DisplayInfoDto>>(
                userIds.Select(id => new DisplayInfoDto(id, $"User-{id.ToString()[..6]}", null)).ToArray()));
    }

    private sealed class SlowLoopbackServer : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loopTask;

        public SlowLoopbackServer()
        {
            int port = GetFreePort();
            BaseUrl = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _loopTask = Task.Run(async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    try
                    {
                        HttpListenerContext ctx = await _listener.GetContextAsync().ConfigureAwait(false);
                        await Task.Delay(2500, _cts.Token).ConfigureAwait(false);
                        ctx.Response.StatusCode = 200;
                        ctx.Response.Close();
                    }
                    catch
                    {
                        break;
                    }
                }
            });
        }

        public string BaseUrl { get; }

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
            try { await _loopTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
            _cts.Dispose();
        }
    }
}
