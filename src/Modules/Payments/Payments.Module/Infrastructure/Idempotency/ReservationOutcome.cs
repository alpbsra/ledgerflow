namespace LedgerFlow.Payments.Infrastructure.Idempotency;

internal enum ReservationOutcome
{
    // The key is ours: run the request, then complete or release the key.
    Reserved,

    // The first request with this key is still running (or crashed): answer 409.
    InProgress,

    // The key was used with a different request: answer 422.
    FingerprintMismatch,

    // The first request finished: replay its stored response.
    Completed,
}
