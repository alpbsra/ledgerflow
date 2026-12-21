using LedgerFlow.Payments.Domain;
using LedgerFlow.Payments.Application;
using LedgerFlow.Payments.Infrastructure;
using LedgerFlow.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LedgerFlow.Payments.Api;

internal static class PaymentEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.MapPost("/", CreatePaymentAsync);
        group.MapGet("/{id:guid}", GetPaymentAsync).WithName("GetPayment");
    }

    private static async Task<IResult> CreatePaymentAsync(
        CreatePaymentRequest request,
        PaymentsDbContext db,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var errors = Validate(request);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }
        var payment = Payment.Create(request.OrderId, Money.Create(request.Amount, request.Currency));
        db.Payments.Add(payment);
        await db.SaveChangesAsync(cancellationToken);

        var logger = loggerFactory.CreateLogger("LedgerFlow.Payments");
        PaymentLog.PaymentCreated(logger, payment.Id, payment.Status);

        return Results.CreatedAtRoute("GetPayment", new { id = payment.Id }, ToResponse(payment));
    }

    private static async Task<IResult> GetPaymentAsync(
        Guid id,
        PaymentsDbContext db,
        CancellationToken cancellationToken)
    {
        var payment = await db.Payments
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        return payment is null ? Results.NotFound() : Results.Ok(ToResponse(payment));
    }

    private static Dictionary<string, string[]> Validate(CreatePaymentRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.OrderId == Guid.Empty)
        {
            errors[nameof(request.OrderId)] = ["Order ID cannot be empty."];
        }
        if (request.Amount <= 0)
        {
            errors[nameof(request.Amount)] = ["Amount must be greater than 0."];
        }
        if (!Money.HasValidPrecision(request.Amount))
        {
            errors[nameof(request.Amount)] = ["Amount cannot have more than two decimal places."];
        }
        if (!Money.IsSupportedCurrency(request.Currency))
        {
            errors[nameof(request.Currency)] = ["Currency must be one of the supported currencies (EUR, USD, GBP, TRY)."];
        }
        return errors;
    }

    private static PaymentResponse ToResponse(Payment payment) =>
        new(payment.Id, payment.OrderId, payment.Status.ToString(), payment.Amount.Amount, payment.Amount.Currency, payment.CreatedAt);
}
