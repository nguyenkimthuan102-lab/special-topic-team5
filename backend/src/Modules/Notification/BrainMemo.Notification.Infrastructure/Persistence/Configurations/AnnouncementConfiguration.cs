using BrainMemo.Notification.Domain.Entities;
using BrainMemo.Notification.Domain.Enums;
using BrainMemo.Notification.Infrastructure.Persistence.Converters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BrainMemo.Notification.Infrastructure.Persistence.Configurations;

internal sealed class AnnouncementConfiguration : IEntityTypeConfiguration<Announcement>
{
    public void Configure(EntityTypeBuilder<Announcement> builder)
    {
        builder.ToTable("ntf_announcement");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasColumnType("binary(16)")
            .HasConversion(new BigEndianGuidBytesConverter())
            .ValueGeneratedNever();

        builder.Property(x => x.Title)
            .HasColumnName("title")
            .HasColumnType($"varchar({Announcement.MaxTitleLength})")
            .HasMaxLength(Announcement.MaxTitleLength)
            .IsRequired();

        builder.Property(x => x.Body)
            .HasColumnName("body")
            .HasColumnType("text")
            .IsRequired();

        builder.Property(x => x.CreatedByUserId)
            .HasColumnName("created_by_user_id")
            .HasColumnType("binary(16)")
            .HasConversion(new BigEndianGuidBytesConverter())
            .HasComment("logical ref idn_user.id (Admin)")
            .IsRequired();

        builder.Property(x => x.DispatchStatus)
            .HasColumnName("dispatch_status")
            .HasColumnType("enum('PENDING','COMPLETED')")
            .HasConversion(
                v => v.ToDatabaseValue(),
                v => AnnouncementDispatchStatusExtensions.ParseAnnouncementDispatchStatus(v))
            .HasDefaultValue(AnnouncementDispatchStatus.Pending)
            .IsRequired();

        builder.Property(x => x.RecipientCount)
            .HasColumnName("recipient_count")
            .HasColumnType("int");

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("datetime(3)")
            .HasConversion(new UtcDateTimeOffsetConverter())
            .HasDefaultValueSql("CURRENT_TIMESTAMP(3)")
            .IsRequired();

        builder.Property(x => x.DispatchedAt)
            .HasColumnName("dispatched_at")
            .HasColumnType("datetime(3)")
            .HasConversion(new NullableUtcDateTimeOffsetConverter());

        builder.HasIndex(x => new { x.DispatchStatus, x.CreatedAt })
            .HasDatabaseName("ix_ntf_announcement_dispatch");
    }
}
