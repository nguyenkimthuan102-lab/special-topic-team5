namespace BrainMemo.Discovery.Domain.Entities;

/// <summary>
/// Authenticated user's search query history (<c>dsc_search_history</c>, FR-DSC-05).
/// Guest searches are never persisted.
/// </summary>
public sealed class SearchHistoryEntry
{
    public const int MaxQueryTextLength = 500;

    private SearchHistoryEntry()
    {
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string QueryText { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }

    public static SearchHistoryEntry Create(Guid id, Guid userId, string queryText, DateTimeOffset createdAt)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("SearchHistoryEntry Id cannot be empty.", nameof(id));
        }

        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId cannot be empty.", nameof(userId));
        }

        if (string.IsNullOrWhiteSpace(queryText))
        {
            throw new ArgumentException("QueryText cannot be empty or whitespace.", nameof(queryText));
        }

        string normalized = queryText.Trim();
        if (normalized.Length > MaxQueryTextLength)
        {
            normalized = normalized[..MaxQueryTextLength];
        }

        return new SearchHistoryEntry
        {
            Id = id,
            UserId = userId,
            QueryText = normalized,
            CreatedAt = createdAt,
        };
    }
}
