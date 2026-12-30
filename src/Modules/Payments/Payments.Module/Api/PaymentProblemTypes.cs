namespace LedgerFlow.Payments.Api;

// Machine-readable ProblemDetails "type" values (RFC 9457), so that clients and our own
// idempotency filter can tell error kinds apart without parsing the English title.
// URNs, because they identify an error kind without pretending to be a web page.
internal static class PaymentProblemTypes
{
    // Nothing was applied because another request kept changing the payment: retrying is safe.
    public const string ConcurrencyConflict = "urn:ledgerflow:problems:concurrency-conflict";
}
