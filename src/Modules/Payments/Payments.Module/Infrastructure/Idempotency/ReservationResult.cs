namespace LedgerFlow.Payments.Infrastructure.Idempotency;

// Existing is the stored record for Completed (to replay it); null otherwise.
internal sealed record ReservationResult(ReservationOutcome Outcome, IdempotencyRecord? Existing);
