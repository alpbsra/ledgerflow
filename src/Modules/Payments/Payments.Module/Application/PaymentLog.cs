using LedgerFlow.Payments.Domain;
using Microsoft.Extensions.Logging;

namespace LedgerFlow.Payments.Application;

internal static partial class PaymentLog
{
    // EventId 2001 (payment created) was retired when creation and submission became one step (2002).

    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = "Payment {PaymentId} submitted to the provider with reference {ProviderReference}")]
    public static partial void PaymentSubmitted(ILogger logger, Guid paymentId, string providerReference);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Information, Message = "Payment {PaymentId} captured")]
    public static partial void PaymentCaptured(ILogger logger, Guid paymentId);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Information, Message = "Payment {PaymentId} voided")]
    public static partial void PaymentVoided(ILogger logger, Guid paymentId);

    [LoggerMessage(EventId = 2005, Level = LogLevel.Information, Message = "Provider result applied to payment {PaymentId}, new status {Status}")]
    public static partial void ProviderResultApplied(ILogger logger, Guid paymentId, PaymentStatus status);

    [LoggerMessage(EventId = 2006, Level = LogLevel.Warning, Message = "Provider result {Outcome} for reference {ProviderReference} ignored; payment is {Status}")]
    public static partial void ProviderResultIgnored(ILogger logger, string providerReference, ProviderOutcome outcome, PaymentStatus status);

    [LoggerMessage(EventId = 2007, Level = LogLevel.Warning, Message = "Payment {PaymentKey} was modified concurrently; gave up after {Attempts} attempts")]
    public static partial void PaymentConcurrencyConflict(ILogger logger, string paymentKey, int attempts);
}
