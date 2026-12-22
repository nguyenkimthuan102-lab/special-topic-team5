using BrainMemo.Discovery.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BrainMemo.Discovery.Infrastructure.Persistence.Configurations;

internal sealed class SearchHistoryEntryConfiguration : IEntityTypeConfiguration<SearchHistoryEntry>
{
    public void Configure(EntityTypeBuilder<SearchHistoryEntry> builder)
    {
        builder.ToTable("dsc_search_history");
        builder.HasKey(h => h.Id);

        builder.Property(h => h.Id)
            .HasColumnName("id")
            .IsRequired();

        builder.Property(h => h.UserId)
            .HasColumnName("user_id")
            .IsRequired();

        builder.Property(h => h.QueryText)
            .HasColumnName("query_text")
            .HasMaxLength(500)
            .IsRequired();

        builder.Property(h => h.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("datetime(3)")
            .IsRequired();

        builder.HasIndex(h => new { h.UserId, h.CreatedAt })
            .HasDatabaseName("ix_dsc_search_history_user");
    }
}
