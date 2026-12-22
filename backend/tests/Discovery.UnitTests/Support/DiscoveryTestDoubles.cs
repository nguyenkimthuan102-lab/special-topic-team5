using BrainMemo.Content.Contracts;
using BrainMemo.Content.Contracts.Dtos;
using BrainMemo.Course.Contracts;
using BrainMemo.Course.Contracts.Dtos;
using BrainMemo.Course.Contracts.Enums;
using BrainMemo.Discovery.Infrastructure.Persistence;
using BrainMemo.Learning.Contracts;
using BrainMemo.Learning.Contracts.Dtos;
using BrainMemo.Profile.Contracts;
using BrainMemo.Profile.Contracts.Dtos;
using BrainMemo.SharedKernel.Pagination;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;

namespace Discovery.UnitTests.Support;

internal static class DiscoveryTestDbFactory
{
    public static DiscoveryDbContext CreateInMemory(string? dbName = null)
    {
        DbContextOptions<DiscoveryDbContext> options = new DbContextOptionsBuilder<DiscoveryDbContext>()
            .UseInMemoryDatabase(dbName ?? $"dsc-unit-{Guid.NewGuid():N}")
            .Options;

        return new DiscoveryDbContext(options);
    }
}

internal sealed class FixedClock(DateTimeOffset utcNow) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;
}

internal sealed class FakeProfileContract : IProfileContract
{
    public Dictionary<Guid, DisplayInfoDto> Profiles { get; } = [];

    public Task<Result<PublicProfileDto>> GetPublicProfile(Guid userId, CancellationToken ct = default) =>
        Task.FromResult(Result.Failure<PublicProfileDto>(Error.NotFound("Not found")));

    public Task<Result<IReadOnlyList<DisplayInfoDto>>> GetDisplayInfo(
        IReadOnlyList<Guid> userIds,
        CancellationToken ct = default)
    {
        IReadOnlyList<DisplayInfoDto> found = userIds
            .Where(Profiles.ContainsKey)
            .Select(id => Profiles[id])
            .ToArray();

        return Task.FromResult(Result.Success(found));
    }
}

internal sealed class FakeContentContract : IContentContract
{
    public Dictionary<Guid, int> PublishedChapterCounts { get; } = [];

    public Result<int> CountPublishedChapters(Guid courseId) =>
        Result.Success(PublishedChapterCounts.GetValueOrDefault(courseId, 0));

    public Result<IReadOnlyList<ChapterInfoDto>> ListPublishedChapters(Guid courseId) =>
        Result.Success<IReadOnlyList<ChapterInfoDto>>([]);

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

internal sealed class FakeLearningContract : ILearningContract
{
    public Dictionary<Guid, List<Guid>> InProgressByUser { get; } = [];
    public Dictionary<(Guid UserId, Guid CourseId), double> ProgressPercent { get; } = [];

    public Result<Page<Guid>> ListInProgressCourses(Guid userId, Guid? afterId, int limit)
    {
        List<Guid> ids = InProgressByUser.TryGetValue(userId, out List<Guid>? found)
            ? found.Take(limit).ToList()
            : [];
        return Result.Success(new Page<Guid>(ids, ids.Count > 0 ? ids[^1] : null, false));
    }

    public Result<CourseProgressDto> GetCourseProgress(Guid userId, Guid courseId)
    {
        double pct = ProgressPercent.GetValueOrDefault((userId, courseId), 0.0);
        return Result.Success(new CourseProgressDto(courseId, pct, [], [], [], null, null));
    }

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

internal sealed class FakeCourseContract : ICourseContract
{
    public List<CourseSnapshotDto> Snapshots { get; } = [];
    public List<EnrollmentFactDto> EnrollmentFacts { get; } = [];
    public List<NominationFactDto> NominationFacts { get; } = [];
    public Dictionary<Guid, string> CoverUrls { get; } = [];
    public int SnapshotFailuresBeforeSuccess { get; set; }
    public Func<Guid?, int, Result<Page<CourseSnapshotDto>>>? ListSnapshotsOverride { get; set; }

    private int _snapshotCallCount;

    public Result<IReadOnlyList<CourseSummaryDto>> GetCourseSummaries(IReadOnlyList<Guid> courseIds, Guid? viewerUserId)
    {
        List<CourseSummaryDto> summaries = [];
        foreach (Guid id in courseIds)
        {
            if (CoverUrls.TryGetValue(id, out string? url))
            {
                summaries.Add(new CourseSummaryDto(id, "Course", null, url, Guid.NewGuid(), "PUBLIC", "UPDATING", true));
            }
        }

        return Result.Success<IReadOnlyList<CourseSummaryDto>>(summaries);
    }

    public Result<Page<CourseSnapshotDto>> ListCourseSnapshots(Guid? afterId, int limit)
    {
        if (ListSnapshotsOverride is not null)
        {
            return ListSnapshotsOverride(afterId, limit);
        }

        _snapshotCallCount++;
        if (_snapshotCallCount <= SnapshotFailuresBeforeSuccess)
        {
            throw new InvalidOperationException("Simulated transient upstream failure.");
        }

        List<CourseSnapshotDto> ordered = Snapshots
            .OrderBy(static s => s.Id)
            .Where(s => !afterId.HasValue || s.Id.CompareTo(afterId.Value) > 0)
            .ToList();

        List<CourseSnapshotDto> page = ordered.Take(limit).ToList();
        bool hasMore = ordered.Count > limit;
        Guid? next = page.Count > 0 ? page[^1].Id : null;
        return Result.Success(new Page<CourseSnapshotDto>(page, next, hasMore));
    }

    public Result<Page<EnrollmentFactDto>> ListEnrollmentFacts(DateTimeOffset? after, int limit)
    {
        List<EnrollmentFactDto> ordered = EnrollmentFacts
            .OrderBy(static e => e.StatusChangedAt)
            .Where(e => !after.HasValue || e.StatusChangedAt > after.Value)
            .ToList();

        List<EnrollmentFactDto> page = ordered.Take(limit).ToList();
        bool hasMore = ordered.Count > limit;
        Guid? next = page.Count > 0 ? page[^1].EnrollmentId : null;
        return Result.Success(new Page<EnrollmentFactDto>(page, next, hasMore));
    }

    public Result<Page<NominationFactDto>> ListNominationFacts(DateTimeOffset? after, int limit)
    {
        List<NominationFactDto> ordered = NominationFacts
            .OrderBy(static n => n.NominatedAt)
            .Where(n => !after.HasValue || n.NominatedAt > after.Value)
            .ToList();

        List<NominationFactDto> page = ordered.Take(limit).ToList();
        bool hasMore = ordered.Count > limit;
        Guid? next = page.Count > 0 ? page[^1].NominationId : null;
        return Result.Success(new Page<NominationFactDto>(page, next, hasMore));
    }

    public Result<CourseAccessDto> GetCourseAccess(Guid courseId, Guid? viewerUserId, AccessPurpose purpose = AccessPurpose.Normal) => throw new NotImplementedException();
    public Result<ChapterAccessResult> CheckChapterAccess(Guid courseId, Guid chapterId, Guid? viewerUserId) => throw new NotImplementedException();
    public Result<Page<CourseSummaryDto>> ListUserCourses(Guid userId, UserCourseRelation relation, CourseAudience audience, Guid? afterId, int limit) => throw new NotImplementedException();
    public Result<BrainMemo.Course.Contracts.Dtos.ReportTargetDto> ResolveReportTarget(Guid courseId, Guid reporterUserId) => throw new NotImplementedException();
    public Result HideCourse(Guid courseId, Guid sanctionId, Guid actorAdminId) => throw new NotImplementedException();
    public Result RestoreCourse(Guid courseId, Guid sanctionId, ActorKind actor) => throw new NotImplementedException();
    public Result<string> PermanentlyDeleteCourse(Guid courseId, Guid actorAdminId) => throw new NotImplementedException();
    public Result<Page<Guid>> ListActiveLearnerIds(Guid courseId, Guid? afterId, int limit) => throw new NotImplementedException();
}
