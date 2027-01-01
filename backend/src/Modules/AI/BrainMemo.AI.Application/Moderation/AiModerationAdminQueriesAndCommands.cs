using BrainMemo.AI.Application.Abstractions;
using BrainMemo.AI.Application.Services;
using BrainMemo.AI.Domain.Entities;
using BrainMemo.AI.Domain.Enums;
using BrainMemo.BuildingBlocks.Abstractions.Cqrs;
using BrainMemo.Identity.Contracts;
using BrainMemo.SharedKernel.Results;

namespace BrainMemo.AI.Application.Moderation;

public sealed record AiModerationScanDto(
    Guid Id,
    Guid SourceEventId,
    string ScanType,
    Guid TargetId,
    Guid? TargetCourseId,
    Guid? TargetOwnerUserId,
    string Status,
    string ModelName,
    string? ModelVersion,
    string? RecommendedAction,
    string? PredictedLabel,
    string? TriggerLayer,
    decimal? Score,
    bool AttitudeFlag,
    decimal? ToxicAttitudeScore,
    string? Sentiment,
    string? AiReason,
    bool Flagged,
    Guid? ModerationReportId,
    int AttemptCount,
    DateTimeOffset? NextRetryAt,
    string? FailureKind,
    string? ErrorMessage,
    DateTimeOffset ScannedAt,
    DateTimeOffset CreatedAt);

public sealed record AiModerationScanPageDto(
    IReadOnlyList<AiModerationScanDto> Items,
    int Page,
    int PageSize,
    int TotalItems,
    int TotalPages);

public sealed record ListAiModerationScansQuery(
    Guid AdminUserId,
    string? Status,
    bool? Flagged,
    Guid? TargetId,
    Guid? CourseId,
    int Page = 1,
    int PageSize = 20) : IQuery<AiModerationScanPageDto>;

public sealed record GetLatestCommentModerationScanQuery(
    Guid AdminUserId,
    Guid CommentId) : IQuery<AiModerationScanDto>;

public sealed record RetryAiModerationScanCommand(
    Guid AdminUserId,
    Guid ScanId) : ICommand<AiModerationScanDto>;

public sealed class ListAiModerationScansQueryHandler(
    IAiModerationScanRepository repository,
    IIdentityContract identityContract) : IQueryHandler<ListAiModerationScansQuery, AiModerationScanPageDto>
{
    public async Task<Result<AiModerationScanPageDto>> Handle(
        ListAiModerationScansQuery request,
        CancellationToken ct)
    {
        Result<bool> adminCheck = await identityContract.IsAdmin(request.AdminUserId, ct).ConfigureAwait(false);
        if (adminCheck.IsFailure || !adminCheck.Value)
        {
            return Result.Failure<AiModerationScanPageDto>(
                Error.Forbidden("Chỉ quản trị viên mới có quyền xem lịch sử quét kiểm duyệt AI."));
        }

        AiModerationScanStatus? status = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            string normalized = request.Status.Replace("_", string.Empty, StringComparison.Ordinal);
            if (!Enum.TryParse<AiModerationScanStatus>(normalized, ignoreCase: true, out AiModerationScanStatus parsed))
            {
                return Result.Failure<AiModerationScanPageDto>(
                    Error.Validation("Trạng thái quét AI không hợp lệ."));
            }

            status = parsed;
        }

        int page = Math.Max(1, request.Page);
        int pageSize = Math.Clamp(request.PageSize, 1, 100);

        (IReadOnlyList<AiModerationScanLog> items, int total) = await repository
            .ListAsync(status, request.Flagged, request.TargetId, request.CourseId, page, pageSize, ct)
            .ConfigureAwait(false);

        int totalPages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)pageSize);
        IReadOnlyList<AiModerationScanDto> dtos = items.Select(AiModerationScanMapper.ToDto).ToArray();

        return Result.Success(new AiModerationScanPageDto(dtos, page, pageSize, total, totalPages));
    }
}

public sealed class GetLatestCommentModerationScanQueryHandler(
    IAiModerationScanRepository repository,
    IIdentityContract identityContract) : IQueryHandler<GetLatestCommentModerationScanQuery, AiModerationScanDto>
{
    public async Task<Result<AiModerationScanDto>> Handle(
        GetLatestCommentModerationScanQuery request,
        CancellationToken ct)
    {
        Result<bool> adminCheck = await identityContract.IsAdmin(request.AdminUserId, ct).ConfigureAwait(false);
        if (adminCheck.IsFailure || !adminCheck.Value)
        {
            return Result.Failure<AiModerationScanDto>(
                Error.Forbidden("Chỉ quản trị viên mới có quyền xem kết quả quét kiểm duyệt AI."));
        }

        AiModerationScanLog? scan = await repository
            .FindLatestByTargetAsync(AiModerationScanType.Comment, request.CommentId, ct)
            .ConfigureAwait(false);

        if (scan is null)
        {
            return Result.Failure<AiModerationScanDto>(
                Error.NotFound("Không tìm thấy bản ghi quét AI cho bình luận này."));
        }

        return Result.Success(AiModerationScanMapper.ToDto(scan));
    }
}

public sealed class RetryAiModerationScanCommandHandler(
    ICommentModerationService moderationService,
    IIdentityContract identityContract) : ICommandHandler<RetryAiModerationScanCommand, AiModerationScanDto>
{
    public async Task<Result<AiModerationScanDto>> Handle(
        RetryAiModerationScanCommand request,
        CancellationToken ct)
    {
        Result<bool> adminCheck = await identityContract.IsAdmin(request.AdminUserId, ct).ConfigureAwait(false);
        if (adminCheck.IsFailure || !adminCheck.Value)
        {
            return Result.Failure<AiModerationScanDto>(
                Error.Forbidden("Chỉ quản trị viên mới có quyền kích hoạt quét lại kiểm duyệt AI."));
        }

        AiModerationScanLog? updated = await moderationService
            .RetryScanAsync(request.ScanId, isManualAdminRetry: true, ct)
            .ConfigureAwait(false);

        if (updated is null)
        {
            return Result.Failure<AiModerationScanDto>(
                Error.NotFound("Không tìm thấy bản ghi quét AI."));
        }

        return Result.Success(AiModerationScanMapper.ToDto(updated));
    }
}

internal static class AiModerationScanMapper
{
    public static AiModerationScanDto ToDto(AiModerationScanLog log) =>
        new(
            Id: log.Id,
            SourceEventId: log.SourceEventId,
            ScanType: FormatScanType(log.ScanType),
            TargetId: log.TargetId,
            TargetCourseId: log.TargetCourseId,
            TargetOwnerUserId: log.TargetOwnerUserId,
            Status: FormatStatus(log.Status),
            ModelName: log.ModelName,
            ModelVersion: log.ModelVersion,
            RecommendedAction: log.RecommendedAction,
            PredictedLabel: log.PredictedLabel,
            TriggerLayer: log.TriggerLayer,
            Score: log.Score,
            AttitudeFlag: log.AttitudeFlag,
            ToxicAttitudeScore: log.ToxicAttitudeScore,
            Sentiment: log.Sentiment,
            AiReason: log.AiReason,
            Flagged: log.Flagged,
            ModerationReportId: log.ModerationReportId,
            AttemptCount: log.AttemptCount,
            NextRetryAt: log.NextRetryAt,
            FailureKind: log.FailureKind,
            ErrorMessage: log.ErrorMessage,
            ScannedAt: log.ScannedAt,
            CreatedAt: log.CreatedAt);

    private static string FormatScanType(AiModerationScanType type) => type switch
    {
        AiModerationScanType.Comment => "COMMENT",
        AiModerationScanType.CourseName => "COURSE_NAME",
        AiModerationScanType.CourseDescription => "COURSE_DESCRIPTION",
        _ => type.ToString().ToUpperInvariant(),
    };

    private static string FormatStatus(AiModerationScanStatus status) => status switch
    {
        AiModerationScanStatus.Pending => "PENDING",
        AiModerationScanStatus.Completed => "COMPLETED",
        AiModerationScanStatus.PendingRetry => "PENDING_RETRY",
        AiModerationScanStatus.Failed => "FAILED",
        AiModerationScanStatus.Skipped => "SKIPPED",
        _ => status.ToString().ToUpperInvariant(),
    };
}
