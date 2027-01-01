using System.Globalization;
using BrainMemo.AI.Application.Abstractions;
using BrainMemo.AI.Application.Options;
using BrainMemo.AI.Domain.Entities;
using BrainMemo.AI.Domain.Enums;
using BrainMemo.BuildingBlocks.Abstractions.Ai;
using BrainMemo.Course.Contracts;
using BrainMemo.Course.Contracts.Dtos;
using BrainMemo.Learning.Contracts.Events;
using BrainMemo.Moderation.Contracts;
using BrainMemo.Moderation.Contracts.Enums;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BrainMemo.AI.Application.Services;

/// <summary>
/// Orchestrates PhoBERT comment moderation end-to-end:
/// CommentCreated -> Idempotency &amp; ONLY_ME guard -> Persist PENDING scan -> IPhoBertClient.ModerateAsync
/// -> Persist full AI result -> Route flagged comments to Moderation via <see cref="IModerationContract.SubmitAiFlag"/>.
/// Never auto-hides/deletes comments, never marks AI failures as safe, and never logs comment text or API keys.
/// </summary>
public sealed class CommentModerationService(
    IPhoBertClient phoBertClient,
    IAiModerationScanRepository scanRepository,
    IModerationContract moderationContract,
    ICourseContract courseContract,
    IClock clock,
    IOptions<AiModerationOptions> options,
    ILogger<CommentModerationService> logger) : ICommentModerationService
{
    private readonly AiModerationOptions _options = options.Value;

    public async Task<AiModerationScanLog?> ModerateCommentCreatedAsync(
        CommentCreated @event,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        // 1. Event-level idempotency: never process the same CommentCreated EventId twice.
        AiModerationScanLog? existingByEvent = await scanRepository
            .FindBySourceEventIdAsync(@event.EventId, ct)
            .ConfigureAwait(false);

        if (existingByEvent is not null)
        {
            logger.LogDebug(
                "Skipping duplicate CommentCreated moderation event {EventId} for comment {CommentId} (existing scan {ScanId}, status={Status}).",
                @event.EventId,
                @event.CommentId,
                existingByEvent.Id,
                existingByEvent.Status);
            return existingByEvent;
        }

        // 2. Target+content idempotency: avoid duplicate scans/reports if re-emitted with a new EventId
        // while an identical scan is already Pending, PendingRetry, or Completed.
        AiModerationScanLog? existingByTarget = await scanRepository
            .FindLatestByTargetAsync(AiModerationScanType.Comment, @event.CommentId, ct)
            .ConfigureAwait(false);

        if (existingByTarget is not null
            && existingByTarget.Status is AiModerationScanStatus.Pending
                or AiModerationScanStatus.PendingRetry
                or AiModerationScanStatus.Completed
            && string.Equals(existingByTarget.ContentSnapshot, @event.Content, StringComparison.Ordinal))
        {
            logger.LogDebug(
                "Skipping duplicate moderation scan for comment {CommentId}: active/completed scan {ScanId} (status={Status}) already exists.",
                @event.CommentId,
                existingByTarget.Id,
                existingByTarget.Status);
            return existingByTarget;
        }

        DateTimeOffset utcNow = clock.UtcNow;

        // 3. Honor AiModerationOptions.Enabled toggle explicitly (never silently mark as KEEP).
        if (!_options.Enabled)
        {
            AiModerationScanLog disabledScan = AiModerationScanLog.CreateSkipped(
                Guid.NewGuid(),
                @event.EventId,
                AiModerationScanType.Comment,
                @event.CommentId,
                @event.CourseId,
                @event.AuthorUserId,
                @event.Content,
                "MODERATION_DISABLED",
                "AI comment moderation is disabled by configuration.",
                utcNow);

            if (!await scanRepository.TryInsertAsync(disabledScan, ct).ConfigureAwait(false))
            {
                return await scanRepository.FindBySourceEventIdAsync(@event.EventId, ct).ConfigureAwait(false);
            }

            return disabledScan;
        }

        // 4. NFR-13 / FR-AI-03: Do not scan comments inside ONLY_ME courses.
        if (IsOnlyMeCourse(@event.CourseId, @event.AuthorUserId))
        {
            AiModerationScanLog skippedScan = AiModerationScanLog.CreateSkipped(
                Guid.NewGuid(),
                @event.EventId,
                AiModerationScanType.Comment,
                @event.CommentId,
                @event.CourseId,
                @event.AuthorUserId,
                @event.Content,
                "ONLY_ME_COURSE",
                "Skipped AI moderation scan for ONLY_ME course.",
                utcNow);

            if (!await scanRepository.TryInsertAsync(skippedScan, ct).ConfigureAwait(false))
            {
                return await scanRepository.FindBySourceEventIdAsync(@event.EventId, ct).ConfigureAwait(false);
            }

            return skippedScan;
        }

        // 5. Persist PENDING scan BEFORE calling external AI service so failure never drops the record.
        // TryInsertAsync handles concurrent duplicate-event race conditions gracefully via unique index uk_ai_scan_source_event.
        AiModerationScanLog scanLog = AiModerationScanLog.CreatePending(
            Guid.NewGuid(),
            @event.EventId,
            AiModerationScanType.Comment,
            @event.CommentId,
            @event.CourseId,
            @event.AuthorUserId,
            @event.Content,
            utcNow);

        if (!await scanRepository.TryInsertAsync(scanLog, ct).ConfigureAwait(false))
        {
            logger.LogDebug(
                "Concurrent duplicate CommentCreated moderation event {EventId} for comment {CommentId} detected via unique constraint; returning winner scan.",
                @event.EventId,
                @event.CommentId);
            return await scanRepository.FindBySourceEventIdAsync(@event.EventId, ct).ConfigureAwait(false);
        }

        await ExecuteScanAsync(scanLog, isRetryPass: false, ct).ConfigureAwait(false);
        return scanLog;
    }

    public async Task<AiModerationScanLog?> RetryScanAsync(
        Guid scanLogId,
        bool isManualAdminRetry = false,
        CancellationToken ct = default)
    {
        AiModerationScanLog? scanLog = await scanRepository
            .FindByIdAsync(scanLogId, ct)
            .ConfigureAwait(false);

        if (scanLog is null)
        {
            return null;
        }

        if (scanLog.Status == AiModerationScanStatus.Completed)
        {
            return scanLog;
        }

        if (isManualAdminRetry)
        {
            scanLog.PrepareManualRetry(clock.UtcNow);
            await scanRepository.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        await ExecuteScanAsync(scanLog, isRetryPass: true, ct).ConfigureAwait(false);
        return scanLog;
    }

    public async Task<int> ProcessDueRetriesAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            return 0;
        }

        DateTimeOffset utcNow = clock.UtcNow;
        DateTimeOffset stalePendingCutoff = utcNow - _options.GetNormalizedStalePendingThreshold();

        IReadOnlyList<AiModerationScanLog> dueScans = await scanRepository
            .ListDueRetriesAsync(utcNow, stalePendingCutoff, _options.GetNormalizedBatchSize(), ct)
            .ConfigureAwait(false);

        int processed = 0;
        foreach (AiModerationScanLog scan in dueScans)
        {
            ct.ThrowIfCancellationRequested();
            await ExecuteScanAsync(scan, isRetryPass: true, ct).ConfigureAwait(false);
            processed++;
        }

        return processed;
    }

    private async Task ExecuteScanAsync(AiModerationScanLog scanLog, bool isRetryPass, CancellationToken ct)
    {
        int maxAttempts = _options.GetNormalizedMaxAttempts();
        int baseDelaySeconds = _options.GetNormalizedBaseDelaySeconds();

        // If AI already evaluated and flagged this scan but SubmitAiFlag previously failed (or crashed mid-flight),
        // retry ONLY the idempotent SubmitAiFlag step without re-invoking PhoBERT.
        if (scanLog.HasAiEvaluation && scanLog.Flagged && !scanLog.ModerationReportId.HasValue)
        {
            await SubmitFlagToModerationAsync(
                scanLog,
                reasonCode: MapReasonCodeFromStored(scanLog),
                description: BuildStoredAdvisoryDescription(scanLog),
                maxAttempts,
                baseDelaySeconds,
                incrementAttemptOnFailure: isRetryPass,
                ct).ConfigureAwait(false);
            return;
        }

        PhoBertModerationResult result;
        try
        {
            PhoBertModerationRequest request = new(
                CommentId: scanLog.TargetId.ToString("D"),
                Text: scanLog.ContentSnapshot,
                UserId: scanLog.TargetOwnerUserId?.ToString("D"),
                PostId: scanLog.TargetCourseId?.ToString("D"));

            result = await phoBertClient.ModerateAsync(request, ct).ConfigureAwait(false);
        }
        catch (PhoBertClientException ex)
        {
            DateTimeOffset failedAt = clock.UtcNow;

            if (ex.FailureKind == PhoBertFailureKind.ServiceUnavailable
                && ex.Message.Contains("disabled", StringComparison.OrdinalIgnoreCase))
            {
                scanLog.MarkSkipped("PHOBERT_DISABLED", "PhoBERT AI client is disabled by configuration.", failedAt);
            }
            else
            {
                scanLog.RecordAiCallFailure(
                    failureKind: ex.FailureKind.ToString(),
                    errorMessage: BuildSafeErrorMessage(ex),
                    isTransient: ex.IsTransient,
                    maxAttempts: maxAttempts,
                    baseRetryDelaySeconds: baseDelaySeconds,
                    utcNow: failedAt);
            }

            await scanRepository.SaveChangesAsync(ct).ConfigureAwait(false);

            logger.LogWarning(
                "PhoBERT comment moderation failed for scan {ScanId}, comment {CommentId}: failureKind={FailureKind}, isTransient={IsTransient}, status={Status}, attempt={Attempt}/{MaxAttempts}.",
                scanLog.Id,
                scanLog.TargetId,
                ex.FailureKind,
                ex.IsTransient,
                scanLog.Status,
                scanLog.AttemptCount,
                maxAttempts);

            return;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            DateTimeOffset failedAt = clock.UtcNow;
            scanLog.RecordAiCallFailure(
                failureKind: "UnexpectedError",
                errorMessage: $"Unexpected moderation error ({ex.GetType().Name}).",
                isTransient: false,
                maxAttempts: maxAttempts,
                baseRetryDelaySeconds: baseDelaySeconds,
                utcNow: failedAt);

            await scanRepository.SaveChangesAsync(ct).ConfigureAwait(false);

            logger.LogError(
                ex,
                "Unexpected error during PhoBERT moderation for scan {ScanId}, comment {CommentId}. Marked as FAILED (never safe).",
                scanLog.Id,
                scanLog.TargetId);

            return;
        }

        DateTimeOffset evaluatedAt = clock.UtcNow;
        bool flagged = result.IsViolation || result.RecommendedAction != PhoBertModerationAction.Keep;
        string actionWire = PhoBertModerationActionParser.ToWireValue(result.RecommendedAction);

        scanLog.RecordAiEvaluation(
            modelVersion: result.ModelVersion,
            recommendedAction: actionWire,
            predictedLabel: result.PredictedLabel,
            triggerLayer: result.TriggerLayer,
            score: (decimal)result.ViolationScore,
            flagged: flagged,
            attitudeFlag: result.AttitudeFlag,
            toxicAttitudeScore: result.ToxicAttitudeScore.HasValue ? (decimal)result.ToxicAttitudeScore.Value : null,
            sentiment: result.Sentiment,
            aiReason: result.Reason,
            utcNow: evaluatedAt);

        if (!flagged)
        {
            scanLog.MarkCompletedClean(evaluatedAt);
            await scanRepository.SaveChangesAsync(ct).ConfigureAwait(false);

            logger.LogInformation(
                "PhoBERT moderation completed CLEAN for scan {ScanId}, comment {CommentId}: action={Action}, score={Score}, model={ModelVersion}.",
                scanLog.Id,
                scanLog.TargetId,
                actionWire,
                scanLog.Score,
                scanLog.ModelVersion);
            return;
        }

        // Persist AI evaluation before calling Moderation so finding is durable even if SubmitAiFlag fails.
        await scanRepository.SaveChangesAsync(ct).ConfigureAwait(false);

        string reasonCode = MapReasonCode(result);
        string description = BuildAdvisoryDescription(result);

        await SubmitFlagToModerationAsync(
            scanLog,
            reasonCode,
            description,
            maxAttempts,
            baseDelaySeconds,
            incrementAttemptOnFailure: false,
            ct).ConfigureAwait(false);
    }

    private async Task SubmitFlagToModerationAsync(
        AiModerationScanLog scanLog,
        string reasonCode,
        string description,
        int maxAttempts,
        int baseDelaySeconds,
        bool incrementAttemptOnFailure,
        CancellationToken ct)
    {
        if (!scanLog.TargetCourseId.HasValue || !scanLog.TargetOwnerUserId.HasValue)
        {
            scanLog.MarkReportSubmissionFailed(
                "Missing TargetCourseId or TargetOwnerUserId required to submit moderation flag.",
                maxAttempts: 1,
                baseRetryDelaySeconds: baseDelaySeconds,
                utcNow: clock.UtcNow,
                incrementAttempt: incrementAttemptOnFailure);
            await scanRepository.SaveChangesAsync(ct).ConfigureAwait(false);
            return;
        }

        try
        {
            // Business rule: AI NEVER auto-hides or auto-deletes comments.
            // Both REPORT_ADMIN and AUTO_HIDE_NO_ADMIN are routed into the Admin moderation queue for human decision.
            Result<Guid> flagResult = await moderationContract.SubmitAiFlag(
                aiFindingId: scanLog.Id,
                targetType: ReportTargetType.Comment,
                targetId: scanLog.TargetId,
                targetCourseId: scanLog.TargetCourseId.Value,
                targetOwnerUserId: scanLog.TargetOwnerUserId.Value,
                reasonCode: reasonCode,
                contentSnapshot: scanLog.ContentSnapshot,
                score: scanLog.Score ?? 0m,
                description: description,
                ct: ct).ConfigureAwait(false);

            if (flagResult.IsSuccess)
            {
                scanLog.MarkCompletedWithReport(flagResult.Value, clock.UtcNow);
                await scanRepository.SaveChangesAsync(ct).ConfigureAwait(false);

                logger.LogInformation(
                    "PhoBERT flagged comment {CommentId} (scan {ScanId}, action={Action}, score={Score}) -> created/linked moderation report {ReportId}.",
                    scanLog.TargetId,
                    scanLog.Id,
                    scanLog.RecommendedAction,
                    scanLog.Score,
                    flagResult.Value);
            }
            else
            {
                scanLog.MarkReportSubmissionFailed(
                    $"Moderation SubmitAiFlag rejected ({flagResult.Error.Code}): {flagResult.Error.Message}",
                    maxAttempts,
                    baseDelaySeconds,
                    clock.UtcNow,
                    incrementAttempt: incrementAttemptOnFailure);
                await scanRepository.SaveChangesAsync(ct).ConfigureAwait(false);

                logger.LogWarning(
                    "SubmitAiFlag returned failure for scan {ScanId}, comment {CommentId}: code={ErrorCode}, status={Status}, attempt={Attempt}/{MaxAttempts}.",
                    scanLog.Id,
                    scanLog.TargetId,
                    flagResult.Error.Code,
                    scanLog.Status,
                    scanLog.AttemptCount,
                    maxAttempts);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            scanLog.MarkReportSubmissionFailed(
                $"SubmitAiFlag threw {ex.GetType().Name}.",
                maxAttempts,
                baseDelaySeconds,
                clock.UtcNow,
                incrementAttempt: incrementAttemptOnFailure);
            await scanRepository.SaveChangesAsync(ct).ConfigureAwait(false);

            logger.LogError(
                ex,
                "Failed submitting AI moderation flag for scan {ScanId}, comment {CommentId}; scheduled status={Status}, attempt={Attempt}/{MaxAttempts}.",
                scanLog.Id,
                scanLog.TargetId,
                scanLog.Status,
                scanLog.AttemptCount,
                maxAttempts);
        }
    }

    private bool IsOnlyMeCourse(Guid courseId, Guid authorUserId)
    {
        try
        {
            Result<CourseAccessDto> access = courseContract.GetCourseAccess(courseId, authorUserId);
            return access.IsSuccess
                && string.Equals(access.Value.AccessMode, "ONLY_ME", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Could not verify course access mode for course {CourseId}; proceeding with moderation scan.",
                courseId);
            return false;
        }
    }

    private static string MapReasonCode(PhoBertModerationResult result)
    {
        string label = result.PredictedLabel.Trim().ToUpperInvariant();

        if (result.RecommendedAction == PhoBertModerationAction.AutoHideNoAdmin)
        {
            return label switch
            {
                "HATE" => "AI_HIGH_RISK_HATE",
                "OFFENSIVE" => "AI_HIGH_RISK_OFFENSIVE",
                _ => "AI_HIGH_RISK_VIOLATION",
            };
        }

        if (string.Equals(result.TriggerLayer, "attitude_detector", StringComparison.OrdinalIgnoreCase)
            || (result.AttitudeFlag && string.Equals(label, "CLEAN", StringComparison.Ordinal)))
        {
            return "AI_TOXIC_ATTITUDE";
        }

        return label switch
        {
            "HATE" => "AI_HATE_SPEECH",
            "OFFENSIVE" => "AI_OFFENSIVE",
            _ => "AI_MODERATION_FLAG",
        };
    }

    private static string MapReasonCodeFromStored(AiModerationScanLog scanLog)
    {
        string label = (scanLog.PredictedLabel ?? string.Empty).Trim().ToUpperInvariant();
        if (string.Equals(scanLog.RecommendedAction, PhoBertModerationActionParser.AutoHideNoAdminWireValue, StringComparison.Ordinal))
        {
            return label switch
            {
                "HATE" => "AI_HIGH_RISK_HATE",
                "OFFENSIVE" => "AI_HIGH_RISK_OFFENSIVE",
                _ => "AI_HIGH_RISK_VIOLATION",
            };
        }

        if (string.Equals(scanLog.TriggerLayer, "attitude_detector", StringComparison.OrdinalIgnoreCase)
            || (scanLog.AttitudeFlag && string.Equals(label, "CLEAN", StringComparison.Ordinal)))
        {
            return "AI_TOXIC_ATTITUDE";
        }

        return label switch
        {
            "HATE" => "AI_HATE_SPEECH",
            "OFFENSIVE" => "AI_OFFENSIVE",
            _ => "AI_MODERATION_FLAG",
        };
    }

    private static string BuildAdvisoryDescription(PhoBertModerationResult result)
    {
        string action = PhoBertModerationActionParser.ToWireValue(result.RecommendedAction);
        string scoreStr = result.ViolationScore.ToString("0.000", CultureInfo.InvariantCulture);
        string attPart = result.AttitudeFlag && result.ToxicAttitudeScore.HasValue
            ? $" | attitudeFlag=true ({result.ToxicAttitudeScore.Value.ToString("0.000", CultureInfo.InvariantCulture)})"
            : string.Empty;
        string sentimentPart = !string.IsNullOrWhiteSpace(result.Sentiment)
            ? $" | sentiment={result.Sentiment}"
            : string.Empty;

        return $"[PhoBERT {result.ModelVersion}] advisory={action} | label={result.PredictedLabel} | score={scoreStr} | layer={result.TriggerLayer}{attPart}{sentimentPart} | {result.Reason}";
    }

    private static string BuildStoredAdvisoryDescription(AiModerationScanLog scanLog)
    {
        string scoreStr = (scanLog.Score ?? 0m).ToString("0.000", CultureInfo.InvariantCulture);
        string attPart = scanLog.AttitudeFlag && scanLog.ToxicAttitudeScore.HasValue
            ? $" | attitudeFlag=true ({scanLog.ToxicAttitudeScore.Value.ToString("0.000", CultureInfo.InvariantCulture)})"
            : string.Empty;
        string sentimentPart = !string.IsNullOrWhiteSpace(scanLog.Sentiment)
            ? $" | sentiment={scanLog.Sentiment}"
            : string.Empty;

        return $"[PhoBERT {scanLog.ModelVersion ?? "unknown"}] advisory={scanLog.RecommendedAction ?? "REPORT_ADMIN"} | label={scanLog.PredictedLabel ?? "UNKNOWN"} | score={scoreStr} | layer={scanLog.TriggerLayer ?? "unknown"}{attPart}{sentimentPart} | {scanLog.AiReason ?? "AI moderation flag"}";
    }

    private static string BuildSafeErrorMessage(PhoBertClientException ex)
    {
        // PhoBertClientException messages are guaranteed PII- and secret-free.
        string statusPart = ex.StatusCode.HasValue
            ? $" (HTTP {ex.StatusCode.Value.ToString(CultureInfo.InvariantCulture)})"
            : string.Empty;
        return $"[{ex.FailureKind}]{statusPart} {ex.Message}";
    }
}
