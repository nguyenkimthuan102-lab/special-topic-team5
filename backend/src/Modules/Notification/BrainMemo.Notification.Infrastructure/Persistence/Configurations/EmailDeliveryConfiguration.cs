using BrainMemo.Notification.Domain.Entities;
using BrainMemo.Notification.Domain.Enums;
using BrainMemo.Notification.Infrastructure.Persistence.Converters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BrainMemo.Notification.Infrastructure.Persistence.Configurations;

internal sealed class EmailDeliveryConfiguration : IEntityTypeConfiguration<EmailDelivery>
{
    private const string TokenTemplatesCheckSql =
        "template NOT IN ('VERIFY_EMAIL','RESET_PASSWORD') OR next_attempt_at IS NULL";

    private const string SentCheckSql =
        "(status = 'SENT') = (sent_at IS NOT NULL)";

    public void Configure(EntityTypeBuilder<EmailDelivery> builder)
    {
        builder.ToTable("ntf_email_delivery", tableBuilder =>
        {
            tableBuilder.HasCheckConstraint("ck_ntf_email_token_templates", TokenTemplatesCheckSql);
            tableBuilder.HasCheckConstraint("ck_ntf_email_sent", SentCheckSql);
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasColumnType("binary(16)")
            .HasConversion(new BigEndianGuidBytesConverter())
            .ValueGeneratedNever();

        builder.Property(x => x.SourceEventId)
            .HasColumnName("source_event_id")
            .HasColumnType("binary(16)")
            .HasConversion(new BigEndianGuidBytesConverter())
            .IsRequired();

        builder.Property(x => x.Template)
            .HasColumnName("template")
            .HasColumnType("enum('VERIFY_EMAIL','RESET_PASSWORD','ACCOUNT_LOCKED')")
            .HasConversion(
                v => v.ToDatabaseValue(),
                v => EmailTemplateExtensions.ParseEmailTemplate(v))
            .IsRequired();

        builder.Property(x => x.RecipientUserId)
            .HasColumnName("recipient_user_id")
            .HasColumnType("binary(16)")
            .HasConversion(new BigEndianGuidBytesConverter())
            .HasComment("logical ref idn_user.id")
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasColumnType("enum('PENDING','SENT','FAILED')")
            .HasConversion(
                v => v.ToDatabaseValue(),
                v => EmailDeliveryStatusExtensions.ParseEmailDeliveryStatus(v))
            .HasDefaultValue(EmailDeliveryStatus.Pending)
            .IsRequired();

        builder.Property(x => x.AttemptCount)
            .HasColumnName("attempt_count")
            .HasColumnType("tinyint")
            .HasDefaultValue((byte)0)
            .IsRequired();

        builder.Property(x => x.NextAttemptAt)
            .HasColumnName("next_attempt_at")
            .HasColumnType("datetime(3)")
            .HasConversion(new NullableUtcDateTimeOffsetConverter());

        builder.Property(x => x.LastAttemptAt)
            .HasColumnName("last_attempt_at")
            .HasColumnType("datetime(3)")
            .HasConversion(new NullableUtcDateTimeOffsetConverter());

        builder.Property(x => x.LastError)
            .HasColumnName("last_error")
            .HasColumnType($"varchar({EmailDelivery.MaxLastErrorLength})")
            .HasMaxLength(EmailDelivery.MaxLastErrorLength);

        builder.Property(x => x.SentAt)
            .HasColumnName("sent_at")
            .HasColumnType("datetime(3)")
            .HasConversion(new NullableUtcDateTimeOffsetConverter());

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("datetime(3)")
            .HasConversion(new UtcDateTimeOffsetConverter())
            .HasDefaultValueSql("CURRENT_TIMESTAMP(3)")
            .IsRequired();

        builder.HasIndex(x => new { x.SourceEventId, x.Template })
            .IsUnique()
            .HasDatabaseName("uk_ntf_email_event_template");

        builder.HasIndex(x => new { x.Status, x.NextAttemptAt })
            .HasDatabaseName("ix_ntf_email_retry");
    }
}
