using BrainMemo.AI.Domain.Enums;
using BrainMemo.SharedKernel.Domain;

namespace BrainMemo.AI.Domain.Entities;

/// <summary>
/// Persisted audit & state record for a PhoBERT AI moderation evaluation (<c>ai_moderation_scan_log</c>).
/// AI results are strictly advisory; this entity never hides or deletes user content.
/// </summary>
public sealed class AiModerationScanLog : AggregateRoot
{
    public const int MaxModelNameLength = 50;
    public const int MaxModelVersionLength = 80;
    public const int MaxActionLength = 30;
    public const int MaxLabelLength = 30;
    public const int MaxTriggerLayerLength = 60;
    public const int MaxSentimentLength = 20;
    public const int MaxFailureKindLength = 50;
    public const int MaxReasonLength = 500;
    public const int MaxErrorMessageLength = 500;
    private const int MaxBackoffSeconds = 3600;

    private AiModerationScanLog()
    {
    }

    private AiModerationScanLog(
        Guid id,
        Guid sourceEventId,
        AiModerationScanType scanType,
        Guid targetId,
        Guid? targetCourseId,
        Guid? targetOwnerUserId,
        string contentSnapshot,
        AiModerationScanStatus status,
        string modelName,
        DateTimeOffset utcNow,
        string? failureKind = null,
        string? errorMessage = null)
        : base(id)
    {
        SourceEventId = sourceEventId;
        ScanType = scanType;
        TargetId = targetId;
        TargetCourseId = targetCourseId;
        TargetOwnerUserId = targetOwnerUserId;
        ContentSnapshot = contentSnapshot;
        Status = status;
        ModelName = modelName;
        Flagged = false;
        AttemptCount = 0;
        FailureKind = Truncate(failureKind, MaxFailureKindLength);
        ErrorMessage = Truncate(errorMessage, MaxErrorMessageLength);
        ScannedAt = utcNow;
        CreatedAt = utcNow;
    }

    public Guid SourceEventId { get; private set; }
    public AiModerationScanType ScanType { get; private set; }
    public Guid TargetId { get; private set; }
    public Guid? TargetCourseId { get; private set; }
    public Guid? TargetOwnerUserId { get; private set; }
    public string ContentSnapshot { get; private set; } = string.Empty;
    public AiModerationScanStatus Status { get; private set; }
    public string ModelName { get; private set; } = "PhoBERT";
    public string? ModelVersion { get; private set; }
    public string? RecommendedAction { get; private set; }
    public string? PredictedLabel { get; private set; }
    public string? TriggerLayer { get; private set; }
    public decimal? Score { get; private set; }
    public bool AttitudeFlag { get; private set; }
    public decimal? ToxicAttitudeScore { get; private set; }
    public string? Sentiment { get; private set; }
    public string? AiReason { get; private set; }
    public bool Flagged { get; private set; }
    public Guid? ModerationReportId { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTimeOffset? NextRetryAt { get; private set; }
    public string? FailureKind { get; private set; }
    public string? ErrorMessage { get; private set; }
    public DateTimeOffset ScannedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public bool HasAiEvaluation => !string.IsNullOrWhiteSpace(RecommendedAction) && Score.HasValue;

    public static AiModerationScanLog CreatePending(
        Guid id,
        Guid sourceEventId,
        AiModerationScanType scanType,
        Guid targetId,
        Guid? targetCourseId,
        Guid? targetOwnerUserId,
        string contentSnapshot,
        DateTimeOffset utcNow,
        string modelName = "PhoBERT")
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Scan ID must not be empty.", nameof(id));
        }

        if (sourceEventId == Guid.Empty)
        {
            throw new ArgumentException("Source event ID must not be empty.", nameof(sourceEventId));
        }

        if (targetId == Guid.Empty)
        {
            throw new ArgumentException("Target ID must not be empty.", nameof(targetId));
        }

        return new AiModerationScanLog(
            id,
            sourceEventId,
            scanType,
            targetId,
            targetCourseId,
            targetOwnerUserId,
            contentSnapshot ?? string.Empty,
            AiModerationScanStatus.Pending,
            Truncate(string.IsNullOrWhiteSpace(modelName) ? "PhoBERT" : modelName, MaxModelNameLength)!,
            utcNow);
    }

    public static AiModerationScanLog CreateSkipped(
        Guid id,
        Guid sourceEventId,
        AiModerationScanType scanType,
        Guid targetId,
        Guid? targetCourseId,
        Guid? targetOwnerUserId,
        string contentSnapshot,
        string reasonCode,
        string reasonMessage,
        DateTimeOffset utcNow,
        string modelName = "PhoBERT")
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Scan ID must not be empty.", nameof(id));
        }

        if (sourceEventId == Guid.Empty)
        {
            throw new ArgumentException("Source event ID must not be empty.", nameof(sourceEventId));
        }

        if (targetId == Guid.Empty)
        {
            throw new ArgumentException("Target ID must not be empty.", nameof(targetId));
        }

        return new AiModerationScanLog(
            id,
            sourceEventId,
            scanType,
            targetId,
            targetCourseId,
            targetOwnerUserId,
            contentSnapshot ?? string.Empty,
            AiModerationScanStatus.Skipped,
            Truncate(string.IsNullOrWhiteSpace(modelName) ? "PhoBERT" : modelName, MaxModelNameLength)!,
            utcNow,
            failureKind: reasonCode,
            errorMessage: reasonMessage);
    }

    public void RecordAiEvaluation(
        string modelVersion,
        string recommendedAction,
        string predictedLabel,
        string triggerLayer,
        decimal score,
        bool flagged,
        bool attitudeFlag,
        decimal? toxicAttitudeScore,
        string? sentiment,
        string? aiReason,
        DateTimeOffset utcNow)
    {
        AttemptCount++;
        ModelVersion = Truncate(modelVersion, MaxModelVersionLength);
        RecommendedAction = Truncate(recommendedAction, MaxActionLength);
        PredictedLabel = Truncate(predictedLabel, MaxLabelLength);
        TriggerLayer = Truncate(triggerLayer, MaxTriggerLayerLength);
        Score = Math.Clamp(Math.Round(score, 4, MidpointRounding.AwayFromZero), 0m, 1m);
        Flagged = flagged;
        AttitudeFlag = attitudeFlag;
        ToxicAttitudeScore = toxicAttitudeScore.HasValue
            ? Math.Clamp(Math.Round(toxicAttitudeScore.Value, 4, MidpointRounding.AwayFromZero), 0m, 1m)
            : null;
        Sentiment = Truncate(sentiment, MaxSentimentLength);
        AiReason = Truncate(aiReason, MaxReasonLength);
        FailureKind = null;
        ErrorMessage = null;
        NextRetryAt = null;
        ScannedAt = utcNow;
    }

    public void MarkCompletedClean(DateTimeOffset utcNow)
    {
        if (!HasAiEvaluation || Flagged)
        {
            throw new InvalidOperationException("Cannot mark a scan completed clean without a non-flagged AI evaluation.");
        }

        Status = AiModerationScanStatus.Completed;
        ModerationReportId = null;
        FailureKind = null;
        ErrorMessage = null;
        NextRetryAt = null;
        ScannedAt = utcNow;
    }

    public void MarkCompletedWithReport(Guid moderationReportId, DateTimeOffset utcNow)
    {
        if (moderationReportId == Guid.Empty)
        {
            throw new ArgumentException("Moderation report ID must not be empty.", nameof(moderationReportId));
        }

        if (!HasAiEvaluation || !Flagged)
        {
            throw new InvalidOperationException("Cannot attach a moderation report to an unflagged scan.");
        }

        Status = AiModerationScanStatus.Completed;
        ModerationReportId = moderationReportId;
        FailureKind = null;
        ErrorMessage = null;
        NextRetryAt = null;
        ScannedAt = utcNow;
    }

    public void MarkReportSubmissionFailed(
        string errorMessage,
        int maxAttempts,
        int baseRetryDelaySeconds,
        DateTimeOffset utcNow,
        bool incrementAttempt = true)
    {
        // Preserves AI evaluation and Flagged=true so retry only submits the moderation report idempotently.
        if (incrementAttempt)
        {
            AttemptCount++;
        }

        int boundedMax = Math.Max(1, maxAttempts);
        FailureKind = "ModerationSubmitFailed";
        ErrorMessage = Truncate(errorMessage, MaxErrorMessageLength);
        ScannedAt = utcNow;

        if (AttemptCount < boundedMax)
        {
            Status = AiModerationScanStatus.PendingRetry;
            NextRetryAt = utcNow.AddSeconds(ComputeBackoffSeconds(AttemptCount, baseRetryDelaySeconds));
        }
        else
        {
            Status = AiModerationScanStatus.Failed;
            NextRetryAt = null;
        }
    }

    public void RecordAiCallFailure(
        string failureKind,
        string errorMessage,
        bool isTransient,
        int maxAttempts,
        int baseRetryDelaySeconds,
        DateTimeOffset utcNow)
    {
        AttemptCount++;
        int boundedMax = Math.Max(1, maxAttempts);

        // Critical invariant: NEVER mark a failed AI scan as KEEP / Completed / Safe.
        RecommendedAction = null;
        PredictedLabel = null;
        TriggerLayer = null;
        Score = null;
        Flagged = false;
        AttitudeFlag = false;
        ToxicAttitudeScore = null;
        Sentiment = null;
        AiReason = null;
        ModerationReportId = null;

        FailureKind = Truncate(failureKind, MaxFailureKindLength);
        ErrorMessage = Truncate(errorMessage, MaxErrorMessageLength);
        ScannedAt = utcNow;

        if (isTransient && AttemptCount < boundedMax)
        {
            Status = AiModerationScanStatus.PendingRetry;
            NextRetryAt = utcNow.AddSeconds(ComputeBackoffSeconds(AttemptCount, baseRetryDelaySeconds));
        }
        else
        {
            Status = AiModerationScanStatus.Failed;
            NextRetryAt = null;
        }
    }

    public void MarkSkipped(string reasonCode, string reasonMessage, DateTimeOffset utcNow)
    {
        Status = AiModerationScanStatus.Skipped;
        FailureKind = Truncate(reasonCode, MaxFailureKindLength);
        ErrorMessage = Truncate(reasonMessage, MaxErrorMessageLength);
        NextRetryAt = null;
        ScannedAt = utcNow;
    }

    public void PrepareManualRetry(DateTimeOffset utcNow)
    {
        if (Status == AiModerationScanStatus.Completed)
        {
            return;
        }

        Status = AiModerationScanStatus.Pending;
        NextRetryAt = null;
        ScannedAt = utcNow;
    }

    private static int ComputeBackoffSeconds(int attemptCount, int baseDelaySeconds)
    {
        int clampedBase = Math.Clamp(baseDelaySeconds, 1, MaxBackoffSeconds);
        int exponent = Math.Clamp(attemptCount - 1, 0, 10);
        long scaled = (long)clampedBase * (1L << exponent);
        return (int)Math.Min(scaled, MaxBackoffSeconds);
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
