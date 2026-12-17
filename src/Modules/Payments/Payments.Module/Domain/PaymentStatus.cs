namespace LedgerFlow.Payments.Domain;

internal enum PaymentStatus
{
    Created,
    Pending,
    Authorized,
    Captured,
    Voided,
    Failed
}

