using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Infrastructure.Persistence.Converters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BrainMemo.Discovery.Infrastructure.Persistence.Configurations;

internal sealed class CourseActivityFactConfiguration : IEntityTypeConfiguration<CourseActivityFact>
{
    public void Configure(EntityTypeBuilder<CourseActivityFact> builder)
    {
        builder.ToTable("dsc_course_activity_fact");
        builder.HasKey(f => f.Id);

        builder.Property(f => f.Id)
            .HasColumnName("id")
            .IsRequired();

        builder.Property(f => f.CourseId)
            .HasColumnName("course_id")
            .IsRequired();

        builder.Property(f => f.ActivityType)
            .HasColumnName("activity_type")
            .HasColumnType("enum('ENROLLMENT_NEW','REVIEW_NEW','NOMINATION_NEW','NOMINATION_WITHDRAWN')")
            .HasConversion<CourseActivityTypeConverter>()
            .IsRequired();

        builder.Property(f => f.UserId)
            .HasColumnName("user_id");

        builder.Property(f => f.SourceEventId)
            .HasColumnName("source_event_id")
            .IsRequired();

        builder.Property(f => f.OccurredAt)
            .HasColumnName("occurred_at")
            .HasColumnType("datetime(3)")
            .IsRequired();

        builder.HasIndex(f => f.SourceEventId)
            .IsUnique()
            .HasDatabaseName("uk_dsc_fact_source_event");

        builder.HasIndex(f => new { f.CourseId, f.ActivityType, f.OccurredAt })
            .HasDatabaseName("ix_dsc_fact_course_type_time");

        builder.HasIndex(f => new { f.ActivityType, f.OccurredAt })
            .HasDatabaseName("ix_dsc_fact_type_time");
    }
}
