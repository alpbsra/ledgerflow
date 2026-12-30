using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LedgerFlow.Payments.Infrastructure.Idempotency;

// Every operation uses its own short-lived DbContext, never the request's scoped one:
// the reservation must be committed BEFORE the request runs, and completing or releasing
// the key must not depend on what the request's own context tracked or rolled back.
internal sealed class IdempotencyStore(DbContextOptions<PaymentsDbContext> options)
{
    public async Task<ReservationResult> ReserveAsync(string key, string requestFingerprint, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        await using var db = new PaymentsDbContext(options);

        var existing = await db.IdempotencyRecords.SingleOrDefaultAsync(r => r.Key == key, cancellationToken);
        if (existing is not null && !existing.IsExpired(now))
        {
            if (existing.RequestFingerprint != requestFingerprint)
            {
                return new ReservationResult(ReservationOutcome.FingerprintMismatch, null);
            }

            return existing.Status == IdempotencyStatus.Completed
                ? new ReservationResult(ReservationOutcome.Completed, existing)
                : new ReservationResult(ReservationOutcome.InProgress, null);
        }

        if (existing is null)
        {
            db.IdempotencyRecords.Add(IdempotencyRecord.Reserve(key, requestFingerprint, now));
        }
        else
        {
            existing.Restart(requestFingerprint, now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsLostRace(exception))
        {
            // Another request with the same key reserved it between our read and our write.
            return new ReservationResult(ReservationOutcome.InProgress, null);
        }

        return new ReservationResult(ReservationOutcome.Reserved, null);
    }

    public async Task CompleteAsync(
        string key,
        int statusCode,
        string? body,
        string? contentType,
        string? location,
        CancellationToken cancellationToken)
    {
        await using var db = new PaymentsDbContext(options);

        var record = await db.IdempotencyRecords.SingleAsync(r => r.Key == key, cancellationToken);
        record.Complete(statusCode, body, contentType, location, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
    }

    // Nothing was decided (validation error, concurrency conflict, unexpected exception):
    // remove the reservation so the client may retry with the same key.
    public async Task ReleaseAsync(string key, CancellationToken cancellationToken)
    {
        await using var db = new PaymentsDbContext(options);

        await db.IdempotencyRecords
            .Where(r => r.Key == key && r.Status == IdempotencyStatus.InProgress)
            .ExecuteDeleteAsync(cancellationToken);
    }

    // A new key inserted twice (unique violation on the primary key), or an expired key
    // restarted twice (the xmin version check failed).
    private static bool IsLostRace(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException
        || exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
