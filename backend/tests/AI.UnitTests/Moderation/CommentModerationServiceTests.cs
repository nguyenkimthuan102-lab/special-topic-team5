using BrainMemo.AI.Application.Abstractions;
using BrainMemo.AI.Application.EventHandlers;
using BrainMemo.AI.Application.Moderation;
using BrainMemo.AI.Application.Options;
using BrainMemo.AI.Application.Services;
using BrainMemo.AI.Domain.Entities;
using BrainMemo.AI.Domain.Enums;
using BrainMemo.AI.Infrastructure.Background;
using BrainMemo.AI.Infrastructure.Persistence;
using BrainMemo.BuildingBlocks.Abstractions.Ai;
using BrainMemo.Course.Contracts;
using BrainMemo.Course.Contracts.Dtos;
using BrainMemo.Course.Contracts.Enums;
using BrainMemo.Identity.Contracts;
using BrainMemo.Learning.Contracts.Events;
using BrainMemo.Moderation.Contracts;
using BrainMemo.Moderation.Contracts.Enums;
using BrainMemo.SharedKernel.Pagination;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;
using Xunit;

namespace AI.UnitTests.Moderation;

public sealed class CommentModerationServiceTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 11, 19, 10, 0, 0, TimeSpan.Zero);

    private sealed class MutableClock(DateTimeOffset initial) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = initial;
    }

    private sealed class FakePhoBertClient : IPhoBertClient
    {
        public int ModerateCalls { get; private set; }
        public Func<PhoBertModerationRequest, PhoBertModerationResult>? OnModerate { get; set; }

        public Task<ModerationScore> Score(string text, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<PhoBertModerationResult> ModerateAsync(PhoBertModerationRequest request, CancellationToken ct = default)
        {
            ModerateCalls++;
            if (OnModerate is null)
            {
                throw new InvalidOperationException("No OnModerate handler configured.");
            }

            return Task.FromResult(OnModerate(request));
        }

        public Task<IReadOnlyList<PhoBertModerationResult>> ModerateBatchAsync(IReadOnlyList<PhoBertModerationRequest> requests, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<PhoBertServiceInfo> GetInfoAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<PhoBertReadinessStatus> IsReadyAsync(CancellationToken ct = default) =>
            Task.FromResult(new PhoBertReadinessStatus(true, "ready", "phobert-v2-mod-0.3.1-dual-sarcasm"));
    }

    private sealed class FakeModerationContract : IModerationContract
    {
        public sealed record SubmittedFlag(
            Guid AiFindingId,
            ReportTargetType TargetType,
            Guid TargetId,
            Guid TargetCourseId,
            Guid TargetOwnerUserId,
            string ReasonCode,
            string ContentSnapshot,
            decimal Score,
            string? Description);

        public List<SubmittedFlag> SubmittedFlags { get; } = [];
        public Func<SubmittedFlag, Result<Guid>>? Handler { get; set; }
        private readonly Dictionary<Guid, Guid> _idempotentReportIds = [];

        public Task<Result<Guid>> SubmitAiFlag(
            Guid aiFindingId,
            ReportTargetType targetType,
            Guid targetId,
            Guid targetCourseId,
            Guid targetOwnerUserId,
            string reasonCode,
            string contentSnapshot,
            decimal score,
            CancellationToken ct = default) =>
            SubmitAiFlag(aiFindingId, targetType, targetId, targetCourseId, targetOwnerUserId, reasonCode, contentSnapshot, score, null, ct);

        public Task<Result<Guid>> SubmitAiFlag(
            Guid aiFindingId,
            ReportTargetType targetType,
            Guid targetId,
            Guid targetCourseId,
            Guid targetOwnerUserId,
            string reasonCode,
            string contentSnapshot,
            decimal score,
            string? description,
            CancellationToken ct = default)
        {
            SubmittedFlag flag = new(aiFindingId, targetType, targetId, targetCourseId, targetOwnerUserId, reasonCode, contentSnapshot, score, description);
            SubmittedFlags.Add(flag);

            if (Handler is not null)
            {
                return Task.FromResult(Handler(flag));
            }

            if (!_idempotentReportIds.TryGetValue(aiFindingId, out Guid reportId))
            {
                reportId = Guid.NewGuid();
                _idempotentReportIds[aiFindingId] = reportId;
            }

            return Task.FromResult(Result.Success(reportId));
        }
    }

    private sealed class FakeCourseContract(string accessMode = "PUBLIC") : ICourseContract
    {
        public Result<CourseAccessDto> GetCourseAccess(Guid courseId, Guid? viewerUserId, AccessPurpose purpose = AccessPurpose.Normal) =>
            Result.Success(new CourseAccessDto(true, "ACTIVE", accessMode, Guid.NewGuid(), false, "ACTIVE", true, true, true, "OK"));

        public Result<ChapterAccessResult> CheckChapterAccess(Guid courseId, Guid chapterId, Guid? viewerUserId) => throw new NotImplementedException();
        public Result<IReadOnlyList<CourseSummaryDto>> GetCourseSummaries(IReadOnlyList<Guid> courseIds, Guid? viewerUserId) => throw new NotImplementedException();
        public Result<Page<CourseSummaryDto>> ListUserCourses(Guid userId, UserCourseRelation relation, CourseAudience audience, Guid? afterId, int limit) => throw new NotImplementedException();
        public Result<ReportTargetDto> ResolveReportTarget(Guid courseId, Guid reporterUserId) => throw new NotImplementedException();
        public Result HideCourse(Guid courseId, Guid sanctionId, Guid actorAdminId) => throw new NotImplementedException();
        public Result RestoreCourse(Guid courseId, Guid sanctionId, ActorKind actor) => throw new NotImplementedException();
        public Result<string> PermanentlyDeleteCourse(Guid courseId, Guid actorAdminId) => throw new NotImplementedException();
        public Result<Page<Guid>> ListActiveLearnerIds(Guid courseId, Guid? afterId, int limit) => throw new NotImplementedException();
        public Result<Page<CourseSnapshotDto>> ListCourseSnapshots(Guid? afterId, int limit) => throw new NotImplementedException();
        public Result<Page<EnrollmentFactDto>> ListEnrollmentFacts(DateTimeOffset? after, int limit) => throw new NotImplementedException();
        public Result<Page<NominationFactDto>> ListNominationFacts(DateTimeOffset? after, int limit) => throw new NotImplementedException();
    }

    private sealed class FakeIdentityContract(bool isAdmin) : IIdentityContract
    {
        public Task<Result<AccountStatusDto>> GetAccountStatus(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(new AccountStatusDto("ACTIVE", null, null, true)));
        public Task<Result<bool>> IsAdmin(Guid userId, CancellationToken ct = default) => Task.FromResult(Result.Success(isAdmin));
        public Task<Result<bool>> IsLastAdmin(Guid userId, CancellationToken ct = default) => Task.FromResult(Result.Success(false));
        public Task<Result<IReadOnlyList<UserSummaryDto>>> GetUserSummary(IReadOnlyList<Guid> userIds, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Result<Page<Guid>>> ListActiveUserIds(Guid? afterId, int limit, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Result<Guid?>> FindUserIdByEmail(string email, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Result> LockAccount(Guid userId, LockType type, DateTimeOffset? until, string reason, Guid sanctionId, Guid actorAdminId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Result> UnlockAccount(Guid userId, string reason, Guid actorAdminId, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private static AiDbContext CreateInMemoryDb()
    {
        DbContextOptions<AiDbContext> options = new DbContextOptionsBuilder<AiDbContext>()
            .UseInMemoryDatabase($"ai_mod_unit_{Guid.NewGuid():N}")
            .Options;
        return new AiDbContext(options);
    }

    private static CommentCreated CreateEvent(string content, Guid? eventId = null, Guid? commentId = null) =>
        new(
            EventId: eventId ?? Guid.NewGuid(),
            OccurredAt: BaseTime,
            CommentId: commentId ?? Guid.NewGuid(),
            CourseId: Guid.NewGuid(),
            ChapterId: Guid.NewGuid(),
            AuthorUserId: Guid.NewGuid(),
            ParentCommentId: null,
            Content: content);

    private static PhoBertModerationResult BuildResult(
        string commentId,
        PhoBertModerationAction action,
        double score,
        string label,
        string triggerLayer = "phobert_onnx+lexical_ensemble",
        bool attitudeFlag = false,
        double? toxicAttitude = null,
        string sentiment = "POSITIVE",
        string reason = "Model decision")
    {
        bool isViolation = action != PhoBertModerationAction.Keep;
        return new PhoBertModerationResult(
            CommentId: commentId,
            ModelVersion: "phobert-v2-mod-0.3.1-dual-sarcasm",
            Action: action,
            RecommendedAction: action,
            IsViolation: isViolation,
            AutoHideRecommended: action == PhoBertModerationAction.AutoHideNoAdmin,
            NotifyAdminRecommended: action == PhoBertModerationAction.ReportAdmin,
            ViolationScore: score,
            PredictedLabel: label,
            CalibratedProbs: new Dictionary<string, double> { ["CLEAN"] = 1.0 - score, ["OFFENSIVE"] = score, ["HATE"] = 0.0 },
            TriggerLayer: triggerLayer,
            Reason: reason,
            LatencyMs: 42.5,
            Sentiment: sentiment,
            NegativeScore: sentiment == "NEGATIVE" ? 0.95 : 0.05,
            SentimentProbs: null,
            ToxicAttitudeScore: toxicAttitude,
            ConstructiveScore: 0.2,
            AttitudeFlag: attitudeFlag);
    }

    [Fact]
    public async Task CleanComment_PersistsCompletedKeepScan_AndDoesNotSubmitModerationReport()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        FakePhoBertClient ai = new()
        {
            OnModerate = req => BuildResult(req.CommentId, PhoBertModerationAction.Keep, 0.015, "CLEAN"),
        };
        FakeModerationContract moderation = new();
        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract(), new MutableClock(BaseTime),
            MsOptions.Create(new AiModerationOptions()), NullLogger<CommentModerationService>.Instance);

        CommentCreated evt = CreateEvent("Bài học rất hay và chi tiết!");
        AiModerationScanLog? log = await service.ModerateCommentCreatedAsync(evt);

        Assert.NotNull(log);
        Assert.Equal(AiModerationScanStatus.Completed, log.Status);
        Assert.Equal("KEEP", log.RecommendedAction);
        Assert.Equal("CLEAN", log.PredictedLabel);
        Assert.False(log.Flagged);
        Assert.Null(log.ModerationReportId);
        Assert.Equal(0.015m, log.Score);
        Assert.Empty(moderation.SubmittedFlags);
    }

    [Fact]
    public async Task ViolatingComment_ReportAdmin_PersistsScanAndSubmitsAiFlagToModeration()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        FakePhoBertClient ai = new()
        {
            OnModerate = req => BuildResult(req.CommentId, PhoBertModerationAction.ReportAdmin, 0.7275, "HATE", sentiment: "NEGATIVE"),
        };
        FakeModerationContract moderation = new();
        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract(), new MutableClock(BaseTime),
            MsOptions.Create(new AiModerationOptions()), NullLogger<CommentModerationService>.Instance);

        CommentCreated evt = CreateEvent("may bi ngu a, noi chuyen vo duyen vkl");
        AiModerationScanLog? log = await service.ModerateCommentCreatedAsync(evt);

        Assert.NotNull(log);
        Assert.Equal(AiModerationScanStatus.Completed, log.Status);
        Assert.Equal("REPORT_ADMIN", log.RecommendedAction);
        Assert.True(log.Flagged);
        Assert.NotNull(log.ModerationReportId);

        Assert.Single(moderation.SubmittedFlags);
        FakeModerationContract.SubmittedFlag flag = moderation.SubmittedFlags[0];
        Assert.Equal(log.Id, flag.AiFindingId);
        Assert.Equal(ReportTargetType.Comment, flag.TargetType);
        Assert.Equal(evt.CommentId, flag.TargetId);
        Assert.Equal("AI_HATE_SPEECH", flag.ReasonCode);
        Assert.Equal(0.7275m, flag.Score);
        Assert.Contains("advisory=REPORT_ADMIN", flag.Description);
    }

    [Fact]
    public async Task HighRiskAutoHideNoAdmin_RoutesToAdminQueueWithHighRiskReason_NeverAutoDeletes()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        FakePhoBertClient ai = new()
        {
            OnModerate = req => BuildResult(req.CommentId, PhoBertModerationAction.AutoHideNoAdmin, 1.0, "HATE", triggerLayer: "rule_filter", sentiment: "NEGATIVE"),
        };
        FakeModerationContract moderation = new();
        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract(), new MutableClock(BaseTime),
            MsOptions.Create(new AiModerationOptions()), NullLogger<CommentModerationService>.Instance);

        CommentCreated evt = CreateEvent("Địt mẹ thằng óc chó này!");
        AiModerationScanLog? log = await service.ModerateCommentCreatedAsync(evt);

        Assert.NotNull(log);
        Assert.Equal(AiModerationScanStatus.Completed, log.Status);
        Assert.Equal("AUTO_HIDE_NO_ADMIN", log.RecommendedAction);
        Assert.True(log.Flagged);
        Assert.NotNull(log.ModerationReportId);

        Assert.Single(moderation.SubmittedFlags);
        Assert.Equal("AI_HIGH_RISK_HATE", moderation.SubmittedFlags[0].ReasonCode);
        Assert.Contains("advisory=AUTO_HIDE_NO_ADMIN", moderation.SubmittedFlags[0].Description);
    }

    [Fact]
    public async Task SarcasmAttitudeViolation_MapsToToxicAttitudeReasonCode()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        FakePhoBertClient ai = new()
        {
            OnModerate = req => BuildResult(
                req.CommentId,
                PhoBertModerationAction.ReportAdmin,
                0.0813,
                "CLEAN",
                triggerLayer: "attitude_detector",
                attitudeFlag: true,
                toxicAttitude: 0.9673,
                sentiment: "NEGATIVE"),
        };
        FakeModerationContract moderation = new();
        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract(), new MutableClock(BaseTime),
            MsOptions.Create(new AiModerationOptions()), NullLogger<CommentModerationService>.Instance);

        CommentCreated evt = CreateEvent("dễ thế mà cũng kêu");
        AiModerationScanLog? log = await service.ModerateCommentCreatedAsync(evt);

        Assert.NotNull(log);
        Assert.True(log.Flagged);
        Assert.True(log.AttitudeFlag);
        Assert.Equal(0.9673m, log.ToxicAttitudeScore);
        Assert.Single(moderation.SubmittedFlags);
        Assert.Equal("AI_TOXIC_ATTITUDE", moderation.SubmittedFlags[0].ReasonCode);
    }

    [Fact]
    public async Task DuplicateCommentCreatedEvent_IsIdempotent_DoesNotCallPhoBertOrSubmitTwice()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        FakePhoBertClient ai = new()
        {
            OnModerate = req => BuildResult(req.CommentId, PhoBertModerationAction.ReportAdmin, 0.75, "OFFENSIVE"),
        };
        FakeModerationContract moderation = new();
        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract(), new MutableClock(BaseTime),
            MsOptions.Create(new AiModerationOptions()), NullLogger<CommentModerationService>.Instance);

        CommentCreated evt = CreateEvent("bình luận vi phạm");

        AiModerationScanLog? first = await service.ModerateCommentCreatedAsync(evt);
        AiModerationScanLog? second = await service.ModerateCommentCreatedAsync(evt);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, ai.ModerateCalls);
        Assert.Single(moderation.SubmittedFlags);
        Assert.Equal(1, await db.ModerationScanLogs.CountAsync());
    }

    [Fact]
    public async Task OnlyMeCourse_SkipsScanExplicitlyWithoutCallingPhoBert()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        FakePhoBertClient ai = new();
        FakeModerationContract moderation = new();
        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract("ONLY_ME"), new MutableClock(BaseTime),
            MsOptions.Create(new AiModerationOptions()), NullLogger<CommentModerationService>.Instance);

        CommentCreated evt = CreateEvent("Personal note");
        AiModerationScanLog? log = await service.ModerateCommentCreatedAsync(evt);

        Assert.NotNull(log);
        Assert.Equal(AiModerationScanStatus.Skipped, log.Status);
        Assert.Equal("ONLY_ME_COURSE", log.FailureKind);
        Assert.Null(log.RecommendedAction);
        Assert.Equal(0, ai.ModerateCalls);
    }

    [Fact]
    public async Task TransientFailure_MarksPendingRetry_NeverSafe_ThenRetryWorkerCompletesWhenAiRecovers()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        MutableClock clock = new(BaseTime);
        bool aiIsDown = true;

        FakePhoBertClient ai = new()
        {
            OnModerate = req =>
            {
                if (aiIsDown)
                {
                    throw new PhoBertClientException(PhoBertFailureKind.NetworkError, "Connection refused.");
                }

                return BuildResult(req.CommentId, PhoBertModerationAction.ReportAdmin, 0.81, "OFFENSIVE");
            },
        };
        FakeModerationContract moderation = new();
        AiModerationOptions opts = new() { MaxScanAttempts = 3, RetryBaseDelaySeconds = 10 };
        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract(), clock,
            MsOptions.Create(opts), NullLogger<CommentModerationService>.Instance);

        CommentCreated evt = CreateEvent("comment while AI down");
        AiModerationScanLog? initial = await service.ModerateCommentCreatedAsync(evt);

        Assert.NotNull(initial);
        Assert.Equal(AiModerationScanStatus.PendingRetry, initial.Status);
        Assert.Equal("NetworkError", initial.FailureKind);
        Assert.Null(initial.RecommendedAction); // NEVER marked KEEP/safe!
        Assert.Null(initial.Score);
        Assert.NotNull(initial.NextRetryAt);
        Assert.Equal(1, initial.AttemptCount);
        Assert.Empty(moderation.SubmittedFlags);

        // AI recovers and clock advances past NextRetryAt
        aiIsDown = false;
        clock.UtcNow = initial.NextRetryAt.Value.AddSeconds(1);

        ServiceCollection services = new();
        services.AddScoped<ICommentModerationService>(_ => service);
        await using ServiceProvider sp = services.BuildServiceProvider();
        AiModerationRetryWorker worker = new(
            sp.GetRequiredService<IServiceScopeFactory>(),
            MsOptions.Create(opts),
            NullLogger<AiModerationRetryWorker>.Instance);

        int processed = await worker.RunSinglePassAsync();
        Assert.Equal(1, processed);

        AiModerationScanLog? reloaded = await repo.FindByIdAsync(initial.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(AiModerationScanStatus.Completed, reloaded.Status);
        Assert.Equal("REPORT_ADMIN", reloaded.RecommendedAction);
        Assert.True(reloaded.Flagged);
        Assert.NotNull(reloaded.ModerationReportId);
        Assert.Equal(2, reloaded.AttemptCount);
        Assert.Single(moderation.SubmittedFlags);
    }

    [Theory]
    [InlineData(PhoBertFailureKind.Unauthorized, 401)]
    [InlineData(PhoBertFailureKind.UnprocessableEntity, 422)]
    [InlineData(PhoBertFailureKind.InvalidJson, 200)]
    [InlineData(PhoBertFailureKind.InvalidSchema, 200)]
    [InlineData(PhoBertFailureKind.UnknownAction, 200)]
    public async Task NonTransientFailure_MarksFailedImmediately_NoRetryScheduled_NeverSafe(
        PhoBertFailureKind kind,
        int statusCode)
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        FakePhoBertClient ai = new()
        {
            OnModerate = _ => throw new PhoBertClientException(kind, "Non-transient failure.", statusCode),
        };
        FakeModerationContract moderation = new();
        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract(), new MutableClock(BaseTime),
            MsOptions.Create(new AiModerationOptions { MaxScanAttempts = 5 }),
            NullLogger<CommentModerationService>.Instance);

        AiModerationScanLog? log = await service.ModerateCommentCreatedAsync(CreateEvent("test text"));

        Assert.NotNull(log);
        Assert.Equal(AiModerationScanStatus.Failed, log.Status);
        Assert.Equal(kind.ToString(), log.FailureKind);
        Assert.Null(log.NextRetryAt);
        Assert.Null(log.RecommendedAction);
        Assert.Equal(1, log.AttemptCount);
        Assert.Empty(moderation.SubmittedFlags);
    }

    [Fact]
    public async Task ModerationSubmitFailure_PreservesAiEvaluation_AndRetrySubmitsFlagWithoutReCallingPhoBert()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        MutableClock clock = new(BaseTime);
        FakePhoBertClient ai = new()
        {
            OnModerate = req => BuildResult(req.CommentId, PhoBertModerationAction.ReportAdmin, 0.85, "HATE"),
        };

        bool failSubmit = true;
        Guid expectedReportId = Guid.NewGuid();
        FakeModerationContract moderation = new()
        {
            Handler = _ => failSubmit
                ? Result.Failure<Guid>(Error.Validation("Temporary failure"))
                : Result.Success(expectedReportId),
        };

        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract(), clock,
            MsOptions.Create(new AiModerationOptions { MaxScanAttempts = 3, RetryBaseDelaySeconds = 10 }),
            NullLogger<CommentModerationService>.Instance);

        AiModerationScanLog? initial = await service.ModerateCommentCreatedAsync(CreateEvent("toxic comment"));

        Assert.NotNull(initial);
        Assert.Equal(AiModerationScanStatus.PendingRetry, initial.Status);
        Assert.True(initial.Flagged);
        Assert.Equal("REPORT_ADMIN", initial.RecommendedAction);
        Assert.Null(initial.ModerationReportId);
        Assert.Equal(1, ai.ModerateCalls);

        // Moderation recovers -> retry should NOT call PhoBERT a second time!
        failSubmit = false;
        clock.UtcNow = initial.NextRetryAt!.Value.AddSeconds(1);

        int processed = await service.ProcessDueRetriesAsync();
        Assert.Equal(1, processed);
        Assert.Equal(1, ai.ModerateCalls);

        AiModerationScanLog? reloaded = await repo.FindByIdAsync(initial.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(AiModerationScanStatus.Completed, reloaded.Status);
        Assert.Equal(expectedReportId, reloaded.ModerationReportId);
    }

    [Fact]
    public async Task RepeatedModerationSubmitFailure_RespectsMaxAttempts_AndTransitionsToFailed_NoInfiniteLoop()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        MutableClock clock = new(BaseTime);
        FakePhoBertClient ai = new()
        {
            OnModerate = req => BuildResult(req.CommentId, PhoBertModerationAction.ReportAdmin, 0.85, "HATE"),
        };
        FakeModerationContract moderation = new()
        {
            Handler = _ => Result.Failure<Guid>(Error.Validation("Persistent rejection")),
        };

        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract(), clock,
            MsOptions.Create(new AiModerationOptions { MaxScanAttempts = 3, RetryBaseDelaySeconds = 10 }),
            NullLogger<CommentModerationService>.Instance);

        AiModerationScanLog? scan = await service.ModerateCommentCreatedAsync(CreateEvent("toxic comment"));
        Assert.NotNull(scan);
        Assert.Equal(AiModerationScanStatus.PendingRetry, scan.Status);
        Assert.Equal(1, scan.AttemptCount);

        // Retry #2 -> still PendingRetry (AttemptCount = 2 < 3)
        clock.UtcNow = scan.NextRetryAt!.Value.AddSeconds(1);
        Assert.Equal(1, await service.ProcessDueRetriesAsync());
        AiModerationScanLog? after2 = await repo.FindByIdAsync(scan.Id);
        Assert.Equal(AiModerationScanStatus.PendingRetry, after2!.Status);
        Assert.Equal(2, after2.AttemptCount);

        // Retry #3 -> hits MaxScanAttempts = 3 -> transitions to FAILED (stops retrying!)
        clock.UtcNow = after2.NextRetryAt!.Value.AddSeconds(1);
        Assert.Equal(1, await service.ProcessDueRetriesAsync());
        AiModerationScanLog? after3 = await repo.FindByIdAsync(scan.Id);
        Assert.Equal(AiModerationScanStatus.Failed, after3!.Status);
        Assert.Equal(3, after3.AttemptCount);
        Assert.Null(after3.NextRetryAt);
        Assert.Equal(1, ai.ModerateCalls); // Never re-called PhoBERT!

        // Subsequent passes find 0 due retries
        clock.UtcNow = clock.UtcNow.AddHours(1);
        Assert.Equal(0, await service.ProcessDueRetriesAsync());
    }

    [Fact]
    public async Task StalePendingScan_AfterServiceCrashOrRestart_IsRecoveredByRetryWorker()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        MutableClock clock = new(BaseTime);

        // Simulate a scan left in PENDING because backend crashed mid-request
        AiModerationScanLog orphaned = AiModerationScanLog.CreatePending(
            Guid.NewGuid(),
            Guid.NewGuid(),
            AiModerationScanType.Comment,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "may bi ngu a, noi chuyen vo duyen vkl",
            BaseTime);
        await repo.AddAsync(orphaned);
        await repo.SaveChangesAsync();

        FakePhoBertClient ai = new()
        {
            OnModerate = req => BuildResult(req.CommentId, PhoBertModerationAction.ReportAdmin, 0.73, "HATE"),
        };
        FakeModerationContract moderation = new();
        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract(), clock,
            MsOptions.Create(new AiModerationOptions { StalePendingRecoverySeconds = 120 }),
            NullLogger<CommentModerationService>.Instance);

        // Before stale threshold (60s): should NOT touch in-flight PENDING scan
        clock.UtcNow = BaseTime.AddSeconds(60);
        Assert.Equal(0, await service.ProcessDueRetriesAsync());

        // Past stale threshold (125s): retry worker recovers and completes it cleanly
        clock.UtcNow = BaseTime.AddSeconds(125);
        Assert.Equal(1, await service.ProcessDueRetriesAsync());

        AiModerationScanLog? recovered = await repo.FindByIdAsync(orphaned.Id);
        Assert.NotNull(recovered);
        Assert.Equal(AiModerationScanStatus.Completed, recovered.Status);
        Assert.True(recovered.Flagged);
        Assert.NotNull(recovered.ModerationReportId);
        Assert.Single(moderation.SubmittedFlags);
    }

    [Fact]
    public async Task ActivePendingScanForSameCommentAndContent_PreventsDuplicateScanWithDifferentEventId()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        MutableClock clock = new(BaseTime);

        Guid commentId = Guid.NewGuid();
        AiModerationScanLog existingPending = AiModerationScanLog.CreatePending(
            Guid.NewGuid(),
            Guid.NewGuid(),
            AiModerationScanType.Comment,
            commentId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "duplicate content",
            BaseTime);
        await repo.AddAsync(existingPending);
        await repo.SaveChangesAsync();

        FakePhoBertClient ai = new();
        FakeModerationContract moderation = new();
        CommentModerationService service = new(
            ai, repo, moderation, new FakeCourseContract(), clock,
            MsOptions.Create(new AiModerationOptions()),
            NullLogger<CommentModerationService>.Instance);

        AiModerationScanLog? result = await service.ModerateCommentCreatedAsync(
            CreateEvent("duplicate content", eventId: Guid.NewGuid(), commentId: commentId));

        Assert.NotNull(result);
        Assert.Equal(existingPending.Id, result.Id);
        Assert.Equal(0, ai.ModerateCalls);
        Assert.Equal(1, await db.ModerationScanLogs.CountAsync());
    }

    [Fact]
    public async Task EventHandler_SuppressesUnexpectedException_SoCommentCreationNeverFails()
    {
        MockFailingModerationService failingService = new();
        CommentCreatedModerationEventHandler handler = new(
            failingService,
            NullLogger<CommentCreatedModerationEventHandler>.Instance);

        await handler.HandleAsync(CreateEvent("normal comment"));
        Assert.Equal(1, failingService.Calls);
    }

    [Fact]
    public async Task AdminQueriesAndRetry_EnforceAdminAuthorization()
    {
        await using AiDbContext db = CreateInMemoryDb();
        AiModerationScanRepository repo = new(db);
        Guid commentId = Guid.NewGuid();
        AiModerationScanLog scan = AiModerationScanLog.CreatePending(
            Guid.NewGuid(), Guid.NewGuid(), AiModerationScanType.Comment, commentId, Guid.NewGuid(), Guid.NewGuid(), "test", BaseTime);
        await repo.AddAsync(scan);
        await repo.SaveChangesAsync();

        Guid nonAdminId = Guid.NewGuid();
        Guid adminId = Guid.NewGuid();

        ListAiModerationScansQueryHandler nonAdminList = new(repo, new FakeIdentityContract(isAdmin: false));
        Result<AiModerationScanPageDto> forbiddenList = await nonAdminList.Handle(
            new ListAiModerationScansQuery(nonAdminId, null, null, null, null), CancellationToken.None);
        Assert.True(forbiddenList.IsFailure);
        Assert.Equal(ErrorCodes.Forbidden, forbiddenList.Error.Code);

        GetLatestCommentModerationScanQueryHandler nonAdminGet = new(repo, new FakeIdentityContract(isAdmin: false));
        Result<AiModerationScanDto> forbiddenGet = await nonAdminGet.Handle(
            new GetLatestCommentModerationScanQuery(nonAdminId, commentId), CancellationToken.None);
        Assert.True(forbiddenGet.IsFailure);
        Assert.Equal(ErrorCodes.Forbidden, forbiddenGet.Error.Code);

        ListAiModerationScansQueryHandler adminList = new(repo, new FakeIdentityContract(isAdmin: true));
        Result<AiModerationScanPageDto> okList = await adminList.Handle(
            new ListAiModerationScansQuery(adminId, "PENDING", null, commentId, null), CancellationToken.None);
        Assert.True(okList.IsSuccess);
        Assert.Single(okList.Value.Items);
        Assert.Equal(scan.Id, okList.Value.Items[0].Id);
    }

    private sealed class MockFailingModerationService : ICommentModerationService
    {
        public int Calls { get; private set; }

        public Task<AiModerationScanLog?> ModerateCommentCreatedAsync(CommentCreated @event, CancellationToken ct = default)
        {
            Calls++;
            throw new InvalidOperationException("Simulated catastrophic DB failure");
        }

        public Task<AiModerationScanLog?> RetryScanAsync(Guid scanLogId, bool isManualAdminRetry = false, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<int> ProcessDueRetriesAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
