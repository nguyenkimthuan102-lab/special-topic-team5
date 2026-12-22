using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Domain.Entities;
using BrainMemo.Notification.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace BrainMemo.Notification.Infrastructure.Persistence;

/// <summary>
/// EF Core repository for <c>ntf_email_delivery</c> enforcing idempotency by <c>(source_event_id, template)</c>.
/// </summary>
internal sealed class EmailDeliveryRepository(NotificationDbContext dbContext) : IEmailDeliveryRepository
{
    private const int MySqlDuplicateEntryErrorNumber = 1062;

    public Task<EmailDelivery?> FindBySourceEventAsync(
        Guid sourceEventId,
        EmailTemplate template,
        CancellationToken ct = default)
    {
        return dbContext.EmailDeliveries
            .FirstOrDefaultAsync(
                x => x.SourceEventId == sourceEventId && x.Template == template,
                ct);
    }

    public async Task<bool> TryInsertAsync(EmailDelivery delivery, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(delivery);

        // Guard for non-relational providers (e.g., EF InMemory) that do not enforce unique indexes.
        bool alreadyExists = await dbContext.EmailDeliveries
            .AsNoTracking()
            .AnyAsync(
                x => x.SourceEventId == delivery.SourceEventId && x.Template == delivery.Template,
                ct)
            .ConfigureAwait(false);

        if (alreadyExists)
        {
            return false;
        }

        await dbContext.EmailDeliveries.AddAsync(delivery, ct).ConfigureAwait(false);
        try
        {
            await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException ex) when (IsDuplicateKeyException(ex))
        {
            dbContext.Entry(delivery).State = EntityState.Detached;
            return false;
        }
    }

    public async Task UpdateAsync(EmailDelivery delivery, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(delivery);

        if (dbContext.Entry(delivery).State == EntityState.Detached)
        {
            dbContext.EmailDeliveries.Update(delivery);
        }

        await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<EmailDelivery>> GetDuePendingAccountLockedAsync(
        DateTimeOffset utcNow,
        int batchSize,
        CancellationToken ct = default)
    {
        int normalizedBatch = Math.Clamp(batchSize, 1, 100);

        return await dbContext.EmailDeliveries
            .Where(x => x.Template == EmailTemplate.AccountLocked
                && x.Status == EmailDeliveryStatus.Pending
                && x.NextAttemptAt != null
                && x.NextAttemptAt <= utcNow)
            .OrderBy(x => x.NextAttemptAt)
            .ThenBy(x => x.Id)
            .Take(normalizedBatch)
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    private static bool IsDuplicateKeyException(DbUpdateException exception)
    {
        Exception? current = exception;
        while (current is not null)
        {
            if (current is MySqlException mysqlEx && mysqlEx.Number == MySqlDuplicateEntryErrorNumber)
            {
                return true;
            }

            current = current.InnerException;
        }

        return false;
    }
}
