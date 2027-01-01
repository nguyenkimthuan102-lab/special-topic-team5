using BrainMemo.AI.Domain.Entities;
using BrainMemo.AI.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BrainMemo.AI.Infrastructure.Persistence.Configurations;

public sealed class AiModerationScanLogConfiguration : IEntityTypeConfiguration<AiModerationScanLog>
{
    public void Configure(EntityTypeBuilder<AiModerationScanLog> builder)
    {
        builder.ToTable("ai_moderation_scan_log");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");

        builder.Property(x => x.SourceEventId)
            .HasColumnName("source_event_id")
            .IsRequired();

        builder.Property(x => x.ScanType)
            .HasColumnName("scan_type")
            .HasConversion(
                v => ToScanTypeString(v),
                v => FromScanTypeString(v))
            .HasMaxLength(30)
            .IsRequired();

        builder.Property(x => x.TargetId)
            .HasColumnName("target_id")
            .IsRequired();

        builder.Property(x => x.TargetCourseId)
            .HasColumnName("target_course_id");

        builder.Property(x => x.TargetOwnerUserId)
            .HasColumnName("target_owner_user_id");

        builder.Property(x => x.ContentSnapshot)
            .HasColumnName("content_snapshot")
            .HasColumnType("text")
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion(
                v => ToStatusString(v),
                v => FromStatusString(v))
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(x => x.ModelName)
            .HasColumnName("model_name")
            .HasMaxLength(AiModerationScanLog.MaxModelNameLength)
            .IsRequired();

        builder.Property(x => x.ModelVersion)
            .HasColumnName("model_version")
            .HasMaxLength(AiModerationScanLog.MaxModelVersionLength);

        builder.Property(x => x.RecommendedAction)
            .HasColumnName("recommended_action")
            .HasMaxLength(AiModerationScanLog.MaxActionLength);

        builder.Property(x => x.PredictedLabel)
            .HasColumnName("predicted_label")
            .HasMaxLength(AiModerationScanLog.MaxLabelLength);

        builder.Property(x => x.TriggerLayer)
            .HasColumnName("trigger_layer")
            .HasMaxLength(AiModerationScanLog.MaxTriggerLayerLength);

        builder.Property(x => x.Score)
            .HasColumnName("score")
            .HasPrecision(5, 4);

        builder.Property(x => x.AttitudeFlag)
            .HasColumnName("attitude_flag")
            .IsRequired();

        builder.Property(x => x.ToxicAttitudeScore)
            .HasColumnName("toxic_attitude_score")
            .HasPrecision(5, 4);

        builder.Property(x => x.Sentiment)
            .HasColumnName("sentiment")
            .HasMaxLength(AiModerationScanLog.MaxSentimentLength);

        builder.Property(x => x.AiReason)
            .HasColumnName("ai_reason")
            .HasMaxLength(AiModerationScanLog.MaxReasonLength);

        builder.Property(x => x.Flagged)
            .HasColumnName("flagged")
            .IsRequired();

        builder.Property(x => x.ModerationReportId)
            .HasColumnName("moderation_report_id");

        builder.Property(x => x.AttemptCount)
            .HasColumnName("attempt_count")
            .IsRequired();

        builder.Property(x => x.NextRetryAt)
            .HasColumnName("next_retry_at");

        builder.Property(x => x.FailureKind)
            .HasColumnName("failure_kind")
            .HasMaxLength(AiModerationScanLog.MaxFailureKindLength);

        builder.Property(x => x.ErrorMessage)
            .HasColumnName("error_message")
            .HasMaxLength(AiModerationScanLog.MaxErrorMessageLength);

        builder.Property(x => x.ScannedAt)
            .HasColumnName("scanned_at")
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.HasIndex(x => x.SourceEventId)
            .IsUnique()
            .HasDatabaseName("uk_ai_scan_source_event");

        builder.HasIndex(x => new { x.ScanType, x.TargetId, x.ScannedAt })
            .HasDatabaseName("ix_ai_scan_target");

        builder.HasIndex(x => new { x.Flagged, x.ModerationReportId, x.ScannedAt })
            .HasDatabaseName("ix_ai_scan_flagged");

        builder.HasIndex(x => x.TargetCourseId)
            .HasDatabaseName("ix_ai_scan_course");

        builder.HasIndex(x => new { x.Status, x.NextRetryAt })
            .HasDatabaseName("ix_ai_scan_retry");
    }

    private static string ToScanTypeString(AiModerationScanType value) => value switch
    {
        AiModerationScanType.Comment => "COMMENT",
        AiModerationScanType.CourseName => "COURSE_NAME",
        AiModerationScanType.CourseDescription => "COURSE_DESCRIPTION",
        _ => "COMMENT",
    };

    private static AiModerationScanType FromScanTypeString(string value) => value switch
    {
        "COURSE_NAME" => AiModerationScanType.CourseName,
        "COURSE_DESCRIPTION" => AiModerationScanType.CourseDescription,
        _ => AiModerationScanType.Comment,
    };

    private static string ToStatusString(AiModerationScanStatus value) => value switch
    {
        AiModerationScanStatus.Pending => "PENDING",
        AiModerationScanStatus.Completed => "COMPLETED",
        AiModerationScanStatus.PendingRetry => "PENDING_RETRY",
        AiModerationScanStatus.Failed => "FAILED",
        AiModerationScanStatus.Skipped => "SKIPPED",
        _ => "PENDING",
    };

    private static AiModerationScanStatus FromStatusString(string value) => value switch
    {
        "COMPLETED" => AiModerationScanStatus.Completed,
        "PENDING_RETRY" => AiModerationScanStatus.PendingRetry,
        "FAILED" => AiModerationScanStatus.Failed,
        "SKIPPED" => AiModerationScanStatus.Skipped,
        _ => AiModerationScanStatus.Pending,
    };
}
