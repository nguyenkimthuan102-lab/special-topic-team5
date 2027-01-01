using BrainMemo.AI.Domain.Entities;
using BrainMemo.AI.Domain.Enums;

namespace BrainMemo.AI.Application.Abstractions;

public interface IAiModerationScanRepository
{
    Task<AiModerationScanLog?> FindByIdAsync(Guid id, CancellationToken ct = default);

    Task<AiModerationScanLog?> FindBySourceEventIdAsync(Guid sourceEventId, CancellationToken ct = default);

    Task<AiModerationScanLog?> FindLatestByTargetAsync(
        AiModerationScanType scanType,
        Guid targetId,
        CancellationToken ct = default);

    Task<IReadOnlyList<AiModerationScanLog>> ListDueRetriesAsync(
        DateTimeOffset utcNow,
        DateTimeOffset stalePendingCutoff,
        int batchSize,
        CancellationToken ct = default);

    Task<(IReadOnlyList<AiModerationScanLog> Items, int TotalCount)> ListAsync(
        AiModerationScanStatus? status,
        bool? flagged,
        Guid? targetId,
        Guid? courseId,
        int page,
        int pageSize,
        CancellationToken ct = default);

    Task AddAsync(AiModerationScanLog scanLog, CancellationToken ct = default);

    /// <summary>
    /// Persists a new scan log and gracefully detects a concurrent unique-key conflict on <c>source_event_id</c>.
    /// Returns <c>true</c> if inserted, or <c>false</c> if another concurrent execution already inserted the same event.
    /// </summary>
    Task<bool> TryInsertAsync(AiModerationScanLog scanLog, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
