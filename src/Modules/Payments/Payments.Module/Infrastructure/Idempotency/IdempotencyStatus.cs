namespace LedgerFlow.Payments.Infrastructure.Idempotency;

internal enum IdempotencyStatus
{
    // Reserved: the first request with this key is running (or crashed while running).
    InProgress,

    // Finished: the stored response is replayed for every retry with this key.
    Completed,
}
