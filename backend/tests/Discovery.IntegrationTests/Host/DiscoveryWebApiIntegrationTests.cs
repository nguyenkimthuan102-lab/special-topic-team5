using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Content.Contracts;
using BrainMemo.Content.Contracts.Dtos;
using BrainMemo.Content.Contracts.Events;
using BrainMemo.Course.Contracts;
using BrainMemo.Course.Contracts.Dtos;
using BrainMemo.Course.Contracts.Enums;
using BrainMemo.Course.Contracts.Events;
using BrainMemo.Discovery.Contracts;
using BrainMemo.Discovery.Infrastructure.Persistence;
using BrainMemo.Learning.Contracts;
using BrainMemo.Learning.Contracts.Dtos;
using BrainMemo.Profile.Contracts;
using BrainMemo.Profile.Contracts.Dtos;
using BrainMemo.Profile.Contracts.Events;
using BrainMemo.SharedKernel.Pagination;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Discovery.IntegrationTests.Host;

public sealed class DiscoveryWebApiIntegrationTests
{
    private const string TestSigningKey = "brainmemo-discovery-integration-test-key-2026-32b";

    [Fact]
    public async Task DiscoveryModule_EventPipelineAndAllFourOpenApiEndpoints_WorkEndToEnd()
    {
        await using DiscoveryWebApiFactory factory = new();
        using HttpClient client = factory.CreateClient();

        // 1. Verify Discovery module registered in /health and all 7 event handlers + rebuild service registered in DI
        HttpResponseMessage healthResp = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);
        using (JsonDocument healthDoc = JsonDocument.Parse(await healthResp.Content.ReadAsStringAsync()))
        {
            string[] modules = healthDoc.RootElement.GetProperty("modules")
                .EnumerateArray()
                .Select(static x => x.GetString()!)
                .ToArray();
            Assert.Contains("Discovery", modules);
        }

        Guid ownerId = UuidV7.NewGuid();
        Guid learnerId = UuidV7.NewGuid();
        Guid publicCourseId = UuidV7.NewGuid();
        Guid privateCourseId = UuidV7.NewGuid();
        Guid onlyMeCourseId = UuidV7.NewGuid();

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Assert.NotNull(scope.ServiceProvider.GetService<IDiscoveryRebuildService>());
            Assert.NotEmpty(scope.ServiceProvider.GetServices<IIntegrationEventHandler<CourseUpserted>>());
            Assert.NotEmpty(scope.ServiceProvider.GetServices<IIntegrationEventHandler<CoursePermanentlyDeleted>>());
            Assert.NotEmpty(scope.ServiceProvider.GetServices<IIntegrationEventHandler<EnrollmentChanged>>());
            Assert.NotEmpty(scope.ServiceProvider.GetServices<IIntegrationEventHandler<NominationChanged>>());
            Assert.NotEmpty(scope.ServiceProvider.GetServices<IIntegrationEventHandler<ChapterPublished>>());
            Assert.NotEmpty(scope.ServiceProvider.GetServices<IIntegrationEventHandler<ChapterDeleted>>());
            Assert.NotEmpty(scope.ServiceProvider.GetServices<IIntegrationEventHandler<ProfileUpdated>>());

            IEventBus bus = scope.ServiceProvider.GetRequiredService<IEventBus>();
            DateTimeOffset now = DateTimeOffset.UtcNow;

            await bus.Publish(new CourseUpserted(
                UuidV7.NewGuid(), now, publicCourseId, Eligible: true, Revision: 1,
                Name: "Modular Monolith with .NET", Description: "Clean Architecture LMS",
                AccessMode: "PUBLIC", Status: "UPDATING", Tags: ["dotnet", "architecture"], OwnerUserId: ownerId));

            await bus.Publish(new CourseUpserted(
                UuidV7.NewGuid(), now.AddSeconds(-5), privateCourseId, Eligible: true, Revision: 1,
                Name: "Private Cohort Architecture", Description: "Basic metadata visible in Discovery",
                AccessMode: "PRIVATE", Status: "UPDATING", Tags: ["architecture"], OwnerUserId: ownerId));

            await bus.Publish(new CourseUpserted(
                UuidV7.NewGuid(), now, onlyMeCourseId, Eligible: false, Revision: 1));

            await bus.Publish(new EnrollmentChanged(
                UuidV7.NewGuid(), now, publicCourseId, ownerId, learnerId, "ENROLL", null, "ACTIVE", true));

            await bus.Publish(new ChapterPublished(
                UuidV7.NewGuid(), now, UuidV7.NewGuid(), publicCourseId, 1, true, [], []));

            await bus.Publish(new ProfileUpdated(
                UuidV7.NewGuid(), now, ownerId, "TS. Nguyễn Kim Thuận", null));
        }

        // 2. GET /api/v1/discovery/home (Guest -> shows PUBLIC & PRIVATE, excludes ONLY_ME)
        HttpResponseMessage homeResp = await client.GetAsync("/api/v1/discovery/home");
        Assert.Equal(HttpStatusCode.OK, homeResp.StatusCode);
        using (JsonDocument homeDoc = JsonDocument.Parse(await homeResp.Content.ReadAsStringAsync()))
        {
            JsonElement recent = homeDoc.RootElement.GetProperty("recentlyUpdated");
            Assert.Equal(2, recent.GetArrayLength());
            string[] homeIds = recent.EnumerateArray().Select(static x => x.GetProperty("id").GetString()!).ToArray();
            Assert.Contains(publicCourseId.ToString(), homeIds);
            Assert.Contains(privateCourseId.ToString(), homeIds);
            Assert.DoesNotContain(onlyMeCourseId.ToString(), homeIds);
            Assert.Equal("TS. Nguyễn Kim Thuận", recent[0].GetProperty("owner").GetProperty("displayName").GetString());
            Assert.Equal(1, recent[0].GetProperty("learnerCount").GetInt32());
            Assert.Equal(0, homeDoc.RootElement.GetProperty("inProgress").GetArrayLength());
        }

        // 3. GET /api/v1/discovery/search-history (Guest -> 401)
        HttpResponseMessage unauthHist = await client.GetAsync("/api/v1/discovery/search-history");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthHist.StatusCode);

        // 4. GET /api/v1/discovery/courses (Authenticated -> filters PUBLIC & PRIVATE independently & saves search history)
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt(learnerId));
        HttpResponseMessage searchResp = await client.GetAsync("/api/v1/discovery/courses?q=Modular&tag=dotnet&accessMode=PUBLIC&sort=NEWEST_LAUNCH&page=1&pageSize=10");
        Assert.Equal(HttpStatusCode.OK, searchResp.StatusCode);
        using (JsonDocument searchDoc = JsonDocument.Parse(await searchResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal(1, searchDoc.RootElement.GetProperty("items").GetArrayLength());
            Assert.Equal(1, searchDoc.RootElement.GetProperty("meta").GetProperty("totalItems").GetInt64());
        }

        HttpResponseMessage privateSearchResp = await client.GetAsync("/api/v1/discovery/courses?accessMode=PRIVATE&tag=architecture&page=1&pageSize=10");
        Assert.Equal(HttpStatusCode.OK, privateSearchResp.StatusCode);
        using (JsonDocument privDoc = JsonDocument.Parse(await privateSearchResp.Content.ReadAsStringAsync()))
        {
            JsonElement items = privDoc.RootElement.GetProperty("items");
            Assert.Equal(1, items.GetArrayLength());
            Assert.Equal(privateCourseId.ToString(), items[0].GetProperty("id").GetString());
            Assert.Equal("PRIVATE", items[0].GetProperty("accessMode").GetString());
        }

        // 5. GET /api/v1/discovery/search-history (Authenticated -> 200 with "Modular")
        HttpResponseMessage authHist = await client.GetAsync("/api/v1/discovery/search-history");
        Assert.Equal(HttpStatusCode.OK, authHist.StatusCode);
        using (JsonDocument histDoc = JsonDocument.Parse(await authHist.Content.ReadAsStringAsync()))
        {
            Assert.Equal(1, histDoc.RootElement.GetArrayLength());
            Assert.Equal("Modular", histDoc.RootElement[0].GetProperty("queryText").GetString());
        }

        // 6. GET /api/v1/discovery/top10 (WEEK LEARNERS -> rank 1 = publicCourseId)
        HttpResponseMessage top10Resp = await client.GetAsync("/api/v1/discovery/top10?metric=LEARNERS&window=WEEK");
        Assert.Equal(HttpStatusCode.OK, top10Resp.StatusCode);
        using (JsonDocument topDoc = JsonDocument.Parse(await top10Resp.Content.ReadAsStringAsync()))
        {
            Assert.Equal(1, topDoc.RootElement.GetArrayLength());
            Assert.Equal(1, topDoc.RootElement[0].GetProperty("rank").GetInt32());
            Assert.Equal(1, topDoc.RootElement[0].GetProperty("count").GetInt32());
            Assert.Equal(publicCourseId.ToString(), topDoc.RootElement[0].GetProperty("course").GetProperty("id").GetString());
        }
    }

    private static string CreateJwt(Guid userId)
    {
        SymmetricSecurityKey key = new(Encoding.UTF8.GetBytes(TestSigningKey));
        SigningCredentials creds = new(key, SecurityAlgorithms.HmacSha256);

        JwtSecurityToken token = new(
            issuer: "brainmemo-api",
            audience: "brainmemo-web",
            claims:
            [
                new Claim("sub", userId.ToString()),
                new Claim("role", "LEARNER"),
                new Claim("account_status", "ACTIVE"),
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private sealed class DiscoveryWebApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbName = $"dsc-host-{Guid.NewGuid():N}";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Issuer"] = "brainmemo-api",
                    ["Jwt:Audience"] = "brainmemo-web",
                    ["Jwt:SigningKey"] = TestSigningKey,
                    ["Outbox:Enabled"] = "false",
                    ["Notification:RetryWorkerEnabled"] = "false",
                });
            });

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDbContextOptionsConfiguration<DiscoveryDbContext>>();
                services.RemoveAll<DbContextOptions<DiscoveryDbContext>>();
                services.RemoveAll<DiscoveryDbContext>();
                services.AddDbContext<DiscoveryDbContext>(o => o.UseInMemoryDatabase(_dbName));

                // Replace upstream DB-backed contracts with lightweight in-memory stubs for host HTTP tests
                services.RemoveAll<IProfileContract>();
                services.RemoveAll<ICourseContract>();
                services.RemoveAll<IContentContract>();
                services.RemoveAll<ILearningContract>();
                services.AddScoped<IProfileContract, StubProfileContract>();
                services.AddScoped<ICourseContract, StubCourseContract>();
                services.AddScoped<IContentContract, StubContentContract>();
                services.AddScoped<ILearningContract, StubLearningContract>();
            });
        }
    }

    private sealed class StubProfileContract : IProfileContract
    {
        public Task<Result<PublicProfileDto>> GetPublicProfile(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Failure<PublicProfileDto>(Error.NotFound("Not found")));

        public Task<Result<IReadOnlyList<DisplayInfoDto>>> GetDisplayInfo(IReadOnlyList<Guid> userIds, CancellationToken ct = default) =>
            Task.FromResult(Result.Success<IReadOnlyList<DisplayInfoDto>>([]));
    }

    private sealed class StubCourseContract : ICourseContract
    {
        public Result<IReadOnlyList<CourseSummaryDto>> GetCourseSummaries(IReadOnlyList<Guid> courseIds, Guid? viewerUserId) =>
            Result.Success<IReadOnlyList<CourseSummaryDto>>([]);
        public Result<Page<CourseSnapshotDto>> ListCourseSnapshots(Guid? afterId, int limit) =>
            Result.Success(new Page<CourseSnapshotDto>([], null, false));
        public Result<Page<EnrollmentFactDto>> ListEnrollmentFacts(DateTimeOffset? after, int limit) =>
            Result.Success(new Page<EnrollmentFactDto>([], null, false));
        public Result<Page<NominationFactDto>> ListNominationFacts(DateTimeOffset? after, int limit) =>
            Result.Success(new Page<NominationFactDto>([], null, false));
        public Result<CourseAccessDto> GetCourseAccess(Guid courseId, Guid? viewerUserId, AccessPurpose purpose = AccessPurpose.Normal) => throw new NotImplementedException();
        public Result<ChapterAccessResult> CheckChapterAccess(Guid courseId, Guid chapterId, Guid? viewerUserId) => throw new NotImplementedException();
        public Result<Page<CourseSummaryDto>> ListUserCourses(Guid userId, UserCourseRelation relation, CourseAudience audience, Guid? afterId, int limit) => throw new NotImplementedException();
        public Result<BrainMemo.Course.Contracts.Dtos.ReportTargetDto> ResolveReportTarget(Guid courseId, Guid reporterUserId) => throw new NotImplementedException();
        public Result HideCourse(Guid courseId, Guid sanctionId, Guid actorAdminId) => throw new NotImplementedException();
        public Result RestoreCourse(Guid courseId, Guid sanctionId, ActorKind actor) => throw new NotImplementedException();
        public Result<string> PermanentlyDeleteCourse(Guid courseId, Guid actorAdminId) => throw new NotImplementedException();
        public Result<Page<Guid>> ListActiveLearnerIds(Guid courseId, Guid? afterId, int limit) => throw new NotImplementedException();
    }

    private sealed class StubContentContract : IContentContract
    {
        public Result<int> CountPublishedChapters(Guid courseId) => Result.Success(1);
        public Result<IReadOnlyList<ChapterInfoDto>> ListPublishedChapters(Guid courseId) => Result.Success<IReadOnlyList<ChapterInfoDto>>([]);
        public Result<IReadOnlyList<ChapterInfoDto>> GetChapterInfo(IReadOnlyList<Guid> chapterIds) => throw new NotImplementedException();
        public Result<PublishedChapterContentDto> GetPublishedChapterContent(Guid chapterId) => throw new NotImplementedException();
        public Result<IReadOnlyList<PublishedBlockRef>> ListPublishedBlocks(Guid? courseId, Guid? chapterId, Guid? afterId, int limit) => throw new NotImplementedException();
        public Result<PublishedBlockRef> GetPublishedBlock(Guid blockId) => throw new NotImplementedException();
        public Result<IReadOnlyList<AssessableBlockDto>> GetAssessableBlocks(Guid courseId) => throw new NotImplementedException();
        public Result<QuizDefinitionDto> GetPublishedQuizDefinition(Guid quizBlockId) => throw new NotImplementedException();
        public Result VerifyQuizPassword(Guid quizBlockId, string password) => throw new NotImplementedException();
        public Result<QuizExceptionDto?> GetQuizExceptions(Guid quizBlockId, Guid userId) => throw new NotImplementedException();
        public Result<DrawnQuizDto> DrawQuizQuestions(Guid quizBlockId) => throw new NotImplementedException();
        public Result<AssignmentDefinitionDto> GetAssignmentDefinition(Guid assignmentBlockId) => throw new NotImplementedException();
        public Result<IReadOnlyList<QuestionDetailDto>> GetQuestionsByIds(IReadOnlyList<Guid> ids, bool includeAnswerKey) => throw new NotImplementedException();
        public Result<PracticeQuestionDto> GetQuestionForPractice(Guid blockId) => throw new NotImplementedException();
        public Result<PracticeResultDto> EvaluatePracticeAnswer(Guid blockId, AnswerPayload answer) => throw new NotImplementedException();
        public Result<ResourceAuthDto> AuthorizeResourceDownload(Guid resourceId, Guid? viewerUserId) => throw new NotImplementedException();
        public Result ImportAiGeneratedQuestions(Guid courseId, Guid requesterUserId, Guid aiJobId, IReadOnlyList<AiQuestionItem> items) => throw new NotImplementedException();
        public Result ImportAiGeneratedFlashcards(Guid chapterId, Guid requesterUserId, Guid aiJobId, IReadOnlyList<Flashcard> cards) => throw new NotImplementedException();
        public Result<string> GetChapterTextForAi(Guid chapterId, Guid requesterUserId) => throw new NotImplementedException();
    }

    private sealed class StubLearningContract : ILearningContract
    {
        public Result<Page<Guid>> ListInProgressCourses(Guid userId, Guid? afterId, int limit) =>
            Result.Success(new Page<Guid>([], null, false));
        public Result<CourseProgressDto> GetCourseProgress(Guid userId, Guid courseId) =>
            Result.Success(new CourseProgressDto(courseId, 0, [], [], [], null, null));
        public Result<bool> IsBlockCompleted(Guid userId, Guid blockId) => throw new NotImplementedException();
        public Result<QuizAttemptSummaryDto> GetQuizAttemptSummary(Guid attemptId) => throw new NotImplementedException();
        public Result<AttemptForGradingDto> GetQuizAttemptForGrading(Guid attemptId) => throw new NotImplementedException();
        public Result ApplyManualQuestionGrades(Guid attemptId, IReadOnlyList<ManualGrade> grades, Guid graderUserId, string? overallFeedback) => throw new NotImplementedException();
        public Result<AssignmentSubmissionDto> GetAssignmentSubmission(Guid submissionId) => throw new NotImplementedException();
        public Result MarkAssignmentGraded(Guid submissionId, DateTimeOffset gradedAt) => throw new NotImplementedException();
        public Result<BrainMemo.Learning.Contracts.Dtos.ReportTargetDto> ResolveReportTarget(Guid commentId, Guid reporterUserId) => throw new NotImplementedException();
        public Result SoftDeleteComment(Guid commentId, Guid actorAdminId) => throw new NotImplementedException();
        public Result RestoreComment(Guid commentId, Guid actorAdminId) => throw new NotImplementedException();
        public Result<CourseLearningStatsDto> GetCourseLearningStats(Guid courseId) => throw new NotImplementedException();
    }
}
