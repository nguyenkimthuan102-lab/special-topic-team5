using BrainMemo.AI.Application.Abstractions;
using BrainMemo.AI.Domain.Entities;
using BrainMemo.AI.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BrainMemo.AI.Infrastructure.Persistence;

public sealed class AiModerationScanRepository(AiDbContext dbContext) : IAiModerationScanRepository
{
    public async Task<AiModerationScanLog?> FindByIdAsync(Guid id, CancellationToken ct = default)
    {
        return await dbContext.ModerationScanLogs
            .FirstOrDefaultAsync(x => x.Id == id, ct)
            .ConfigureAwait(false);
    }

    public async Task<AiModerationScanLog?> FindBySourceEventIdAsync(Guid sourceEventId, CancellationToken ct = default)
    {
        return await dbContext.ModerationScanLogs
            .FirstOrDefaultAsync(x => x.SourceEventId == sourceEventId, ct)
            .ConfigureAwait(false);
    }

    public async Task<AiModerationScanLog?> FindLatestByTargetAsync(
        AiModerationScanType scanType,
        Guid targetId,
        CancellationToken ct = default)
    {
        return await dbContext.ModerationScanLogs
            .Where(x => x.ScanType == scanType && x.TargetId == targetId)
            .OrderByDescending(x => x.ScannedAt)
            .ThenByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AiModerationScanLog>> ListDueRetriesAsync(
        DateTimeOffset utcNow,
        DateTimeOffset stalePendingCutoff,
        int batchSize,
        CancellationToken ct = default)
    {
        int clampedBatch = Math.Clamp(batchSize, 1, 100);
        return await dbContext.ModerationScanLogs
            .Where(x =>
                (x.Status == AiModerationScanStatus.PendingRetry && (x.NextRetryAt == null || x.NextRetryAt <= utcNow))
                || (x.Status == AiModerationScanStatus.Pending && x.ScannedAt <= stalePendingCutoff))
            .OrderBy(x => x.NextRetryAt ?? x.ScannedAt)
            .ThenBy(x => x.CreatedAt)
            .Take(clampedBatch)
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task<(IReadOnlyList<AiModerationScanLog> Items, int TotalCount)> ListAsync(
        AiModerationScanStatus? status,
        bool? flagged,
        Guid? targetId,
        Guid? courseId,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        IQueryable<AiModerationScanLog> query = dbContext.ModerationScanLogs.AsNoTracking();

        if (status.HasValue)
        {
            query = query.Where(x => x.Status == status.Value);
        }

        if (flagged.HasValue)
        {
            query = query.Where(x => x.Flagged == flagged.Value);
        }

        if (targetId.HasValue)
        {
            query = query.Where(x => x.TargetId == targetId.Value);
        }

        if (courseId.HasValue)
        {
            query = query.Where(x => x.TargetCourseId == courseId.Value);
        }

        int total = await query.CountAsync(ct).ConfigureAwait(false);
        List<AiModerationScanLog> items = await query
            .OrderByDescending(x => x.CreatedAt)
            .Skip((Math.Max(1, page) - 1) * Math.Clamp(pageSize, 1, 100))
            .Take(Math.Clamp(pageSize, 1, 100))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return (items, total);
    }

    public async Task AddAsync(AiModerationScanLog scanLog, CancellationToken ct = default)
    {
        await dbContext.ModerationScanLogs.AddAsync(scanLog, ct).ConfigureAwait(false);
    }

    public async Task<bool> TryInsertAsync(AiModerationScanLog scanLog, CancellationToken ct = default)
    {
        await dbContext.ModerationScanLogs.AddAsync(scanLog, ct).ConfigureAwait(false);
        try
        {
            await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException)
        {
            dbContext.Entry(scanLog).State = EntityState.Detached;

            bool alreadyExists = await dbContext.ModerationScanLogs
                .AsNoTracking()
                .AnyAsync(x => x.SourceEventId == scanLog.SourceEventId, ct)
                .ConfigureAwait(false);

            if (alreadyExists)
            {
                return false;
            }

            throw;
        }
    }

    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
