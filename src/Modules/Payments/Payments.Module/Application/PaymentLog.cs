using LedgerFlow.Payments.Domain;
using Microsoft.Extensions.Logging;

namespace LedgerFlow.Payments.Application;

internal static partial class PaymentLog
{
    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Payment created {PaymentId} and status {Status}")]
    public static partial void PaymentCreated(ILogger logger, Guid paymentId, PaymentStatus status);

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
}
