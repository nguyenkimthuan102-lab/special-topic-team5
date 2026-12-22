using BrainMemo.Notification.Domain.Entities;
using BrainMemo.Notification.Domain.Enums;
using BrainMemo.Notification.Infrastructure.Persistence.Converters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BrainMemo.Notification.Infrastructure.Persistence.Configurations;

internal sealed class NotificationItemConfiguration : IEntityTypeConfiguration<NotificationItem>
{
    private const string AnnouncementCheckSql =
        "(type = 'SYSTEM_ANNOUNCEMENT') = (announcement_id IS NOT NULL)";

    public void Configure(EntityTypeBuilder<NotificationItem> builder)
    {
        builder.ToTable("ntf_notification", tableBuilder =>
            tableBuilder.HasCheckConstraint("ck_ntf_notification_announcement", AnnouncementCheckSql));

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasColumnType("binary(16)")
            .HasConversion(new BigEndianGuidBytesConverter())
            .ValueGeneratedNever();

        builder.Property(x => x.RecipientUserId)
            .HasColumnName("recipient_user_id")
            .HasColumnType("binary(16)")
            .HasConversion(new BigEndianGuidBytesConverter())
            .HasComment("logical ref idn_user.id")
            .IsRequired();

        builder.Property(x => x.Type)
            .HasColumnName("type")
            .HasColumnType("enum('ENROLLMENT_INVITE_JOIN','ENROLLMENT','COMMENT','GRADE_FEEDBACK','NEW_CHAPTER','REPORT_RESULT','SANCTION','SYSTEM_ANNOUNCEMENT')")
            .HasConversion(
                v => v.ToDatabaseValue(),
                v => NotificationTypeExtensions.ParseNotificationType(v))
            .IsRequired();

        builder.Property(x => x.Payload)
            .HasColumnName("payload")
            .HasColumnType("json")
            .IsRequired();

        builder.Property(x => x.SourceEventId)
            .HasColumnName("source_event_id")
            .HasColumnType("binary(16)")
            .HasConversion(new BigEndianGuidBytesConverter())
            .IsRequired();

        builder.Property(x => x.AnnouncementId)
            .HasColumnName("announcement_id")
            .HasColumnType("binary(16)")
            .HasConversion(new NullableBigEndianGuidBytesConverter());

        builder.Property(x => x.ReadAt)
            .HasColumnName("read_at")
            .HasColumnType("datetime(3)")
            .HasConversion(new NullableUtcDateTimeOffsetConverter());

        builder.Property(x => x.DeletedAt)
            .HasColumnName("deleted_at")
            .HasColumnType("datetime(3)")
            .HasConversion(new NullableUtcDateTimeOffsetConverter());

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("datetime(3)")
            .HasConversion(new UtcDateTimeOffsetConverter())
            .HasDefaultValueSql("CURRENT_TIMESTAMP(3)")
            .IsRequired();

        builder.HasIndex(x => new { x.SourceEventId, x.RecipientUserId })
            .IsUnique()
            .HasDatabaseName("uk_ntf_notification_event_recipient");

        builder.HasIndex(x => new { x.RecipientUserId, x.DeletedAt, x.CreatedAt })
            .HasDatabaseName("ix_ntf_notification_inbox");

        builder.HasIndex(x => new { x.RecipientUserId, x.ReadAt, x.DeletedAt })
            .HasDatabaseName("ix_ntf_notification_unread");

        builder.HasIndex(x => x.AnnouncementId)
            .HasDatabaseName("ix_ntf_notification_announcement");

        builder.HasOne(x => x.Announcement)
            .WithMany()
            .HasForeignKey(x => x.AnnouncementId)
            .HasConstraintName("fk_ntf_notification_announcement")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
