namespace LedgerFlow.Payments.Application;

internal enum PaymentOperationStatus
{
    Ok,
    NotFound,

    // The move is not allowed from the payment's current status.
    NotAllowed,

    // Provider results only: the payment is already in the reported status.
    AlreadyApplied,

    // Another request kept changing the payment while this one tried to; nothing was saved.
    Conflict,
}
