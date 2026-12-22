using System.Text.Json;
using BrainMemo.Discovery.Domain.Enums;

namespace BrainMemo.Discovery.Domain.Entities;

/// <summary>
/// Read model projection (<c>dsc_course_entry</c>) containing only Discovery-eligible courses (PUBLIC or PRIVATE).
/// ONLY_ME, hidden, and deleted courses are never stored in this table.
/// </summary>
public sealed class CourseEntry
{
    public const int MaxOwnerDisplayNameLength = 100;
    public const int MaxCourseNameLength = 200;
    public const int MaxCoverStorageKeyLength = 500;

    private CourseEntry()
    {
    }

    public Guid CourseId { get; private set; }
    public Guid OwnerUserId { get; private set; }
    public string OwnerDisplayName { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? CoverStorageKey { get; private set; }
    public DiscoveryAccessMode AccessMode { get; private set; }
    public DiscoveryCourseStatus CourseStatus { get; private set; }
    public string? TagListJson { get; private set; }
    public uint LearnerCount { get; private set; }
    public uint ReviewCount { get; private set; }
    public decimal? AvgRating { get; private set; }
    public uint NominationCount { get; private set; }
    public uint CommentCount { get; private set; }
    public uint PublishedChapterCount { get; private set; }
    public DateTimeOffset LastUpdatedAt { get; private set; }
    public DateTimeOffset? FirstPublishedAt { get; private set; }
    public uint SourceRevision { get; private set; }
    public DateTimeOffset SyncedAt { get; private set; }

    public static CourseEntry Create(
        Guid courseId,
        Guid ownerUserId,
        string ownerDisplayName,
        string name,
        string? description,
        string? coverStorageKey,
        DiscoveryAccessMode accessMode,
        DiscoveryCourseStatus courseStatus,
        IReadOnlyList<string>? tags,
        uint sourceRevision,
        DateTimeOffset lastUpdatedAt,
        DateTimeOffset syncedAt,
        uint publishedChapterCount = 0,
        DateTimeOffset? firstPublishedAt = null)
    {
        if (courseId == Guid.Empty)
        {
            throw new ArgumentException("CourseId cannot be empty.", nameof(courseId));
        }

        if (ownerUserId == Guid.Empty)
        {
            throw new ArgumentException("OwnerUserId cannot be empty.", nameof(ownerUserId));
        }

        return new CourseEntry
        {
            CourseId = courseId,
            OwnerUserId = ownerUserId,
            OwnerDisplayName = NormalizeText(ownerDisplayName, MaxOwnerDisplayNameLength, "Người dùng"),
            Name = NormalizeText(name, MaxCourseNameLength, "Khóa học"),
            Description = description,
            CoverStorageKey = TruncateOptional(coverStorageKey, MaxCoverStorageKeyLength),
            AccessMode = accessMode,
            CourseStatus = courseStatus,
            TagListJson = SerializeTags(tags),
            LearnerCount = 0,
            ReviewCount = 0,
            AvgRating = null,
            NominationCount = 0,
            CommentCount = 0,
            PublishedChapterCount = publishedChapterCount,
            LastUpdatedAt = lastUpdatedAt,
            FirstPublishedAt = publishedChapterCount > 0 ? firstPublishedAt : null,
            SourceRevision = sourceRevision,
            SyncedAt = syncedAt,
        };
    }

    /// <summary>
    /// Applies an eligible <c>CourseUpserted</c> event only if <paramref name="revision"/> is newer or equal
    /// to <see cref="SourceRevision"/> (per THIET_KE_CSDL §3.9.5.1). Returns false when stale.
    /// </summary>
    public bool TryApplyUpsert(
        Guid ownerUserId,
        string? ownerDisplayName,
        string name,
        string? description,
        string? coverStorageKey,
        DiscoveryAccessMode accessMode,
        DiscoveryCourseStatus courseStatus,
        IReadOnlyList<string>? tags,
        uint revision,
        DateTimeOffset occurredAt,
        DateTimeOffset syncedAt)
    {
        if (revision < SourceRevision)
        {
            return false;
        }

        if (revision == SourceRevision)
        {
            // Duplicate delivery of the exact same revision is a no-op.
            return false;
        }

        OwnerUserId = ownerUserId;
        if (!string.IsNullOrWhiteSpace(ownerDisplayName))
        {
            OwnerDisplayName = NormalizeText(ownerDisplayName, MaxOwnerDisplayNameLength, OwnerDisplayName);
        }

        Name = NormalizeText(name, MaxCourseNameLength, Name);
        Description = description;
        if (coverStorageKey is not null)
        {
            CoverStorageKey = TruncateOptional(coverStorageKey, MaxCoverStorageKeyLength);
        }

        AccessMode = accessMode;
        CourseStatus = courseStatus;
        TagListJson = SerializeTags(tags);
        LastUpdatedAt = occurredAt;
        SourceRevision = revision;
        SyncedAt = syncedAt;
        return true;
    }

    public bool ShouldDeleteForIneligibleRevision(uint revision) => revision >= SourceRevision;

    public void IncrementLearnerCount(DateTimeOffset syncedAt)
    {
        LearnerCount++;
        SyncedAt = syncedAt;
    }

    public void DecrementLearnerCount(DateTimeOffset syncedAt)
    {
        if (LearnerCount > 0)
        {
            LearnerCount--;
        }

        SyncedAt = syncedAt;
    }

    public void IncrementNominationCount(DateTimeOffset syncedAt)
    {
        NominationCount++;
        SyncedAt = syncedAt;
    }

    public void DecrementNominationCount(DateTimeOffset syncedAt)
    {
        if (NominationCount > 0)
        {
            NominationCount--;
        }

        SyncedAt = syncedAt;
    }

    public void ApplyChapterPublished(int publishedChapterCount, DateTimeOffset occurredAt, DateTimeOffset syncedAt)
    {
        uint normalizedCount = publishedChapterCount < 0 ? 0u : (uint)publishedChapterCount;
        PublishedChapterCount = normalizedCount;

        if (normalizedCount > 0 && FirstPublishedAt is null)
        {
            FirstPublishedAt = occurredAt;
        }

        if (occurredAt > LastUpdatedAt)
        {
            LastUpdatedAt = occurredAt;
        }

        SyncedAt = syncedAt;
    }

    public void ApplyChapterDeleted(int remainingPublishedChapterCount, DateTimeOffset syncedAt)
    {
        uint normalizedCount = remainingPublishedChapterCount < 0 ? 0u : (uint)remainingPublishedChapterCount;
        PublishedChapterCount = normalizedCount;
        if (normalizedCount == 0)
        {
            FirstPublishedAt = null;
        }

        SyncedAt = syncedAt;
    }

    public void UpdateOwnerDisplayName(string displayName, DateTimeOffset syncedAt)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return;
        }

        OwnerDisplayName = NormalizeText(displayName, MaxOwnerDisplayNameLength, OwnerDisplayName);
        SyncedAt = syncedAt;
    }

    /// <summary>
    /// Overwrites projection fields deterministically during a full Discovery rebuild.
    /// </summary>
    public void ApplyRebuildSnapshot(
        Guid ownerUserId,
        string ownerDisplayName,
        string name,
        string? description,
        DiscoveryAccessMode accessMode,
        DiscoveryCourseStatus courseStatus,
        IReadOnlyList<string>? tags,
        uint revision,
        DateTimeOffset lastUpdatedAt,
        uint learnerCount,
        uint nominationCount,
        uint publishedChapterCount,
        DateTimeOffset? firstPublishedAt,
        DateTimeOffset syncedAt)
    {
        OwnerUserId = ownerUserId;
        OwnerDisplayName = NormalizeText(ownerDisplayName, MaxOwnerDisplayNameLength, "Người dùng");
        Name = NormalizeText(name, MaxCourseNameLength, "Khóa học");
        Description = description;
        AccessMode = accessMode;
        CourseStatus = courseStatus;
        TagListJson = SerializeTags(tags);
        LearnerCount = learnerCount;
        NominationCount = nominationCount;
        PublishedChapterCount = publishedChapterCount;
        FirstPublishedAt = publishedChapterCount > 0 ? firstPublishedAt : null;
        LastUpdatedAt = lastUpdatedAt;
        SourceRevision = revision;
        SyncedAt = syncedAt;
    }

    public IReadOnlyList<string> GetTags()
    {
        if (string.IsNullOrWhiteSpace(TagListJson))
        {
            return [];
        }

        try
        {
            string[]? parsed = JsonSerializer.Deserialize<string[]>(TagListJson);
            return parsed ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? SerializeTags(IReadOnlyList<string>? tags)
    {
        if (tags is null || tags.Count == 0)
        {
            return "[]";
        }

        string[] cleaned = tags
            .Where(static t => !string.IsNullOrWhiteSpace(t))
            .Select(static t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return JsonSerializer.Serialize(cleaned);
    }

    private static string NormalizeText(string? raw, int maxLength, string fallback)
    {
        string trimmed = string.IsNullOrWhiteSpace(raw) ? fallback : raw.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static string? TruncateOptional(string? raw, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string trimmed = raw.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
