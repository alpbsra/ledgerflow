using LedgerFlow.Payments.Application;
using LedgerFlow.Payments.Domain;
using LedgerFlow.Payments.Infrastructure;
using LedgerFlow.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Payments.Api;

internal static class PaymentEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapPost("/", CreatePaymentAsync).RequireIdempotencyKey();
        group.MapGet("/{id:guid}", GetPaymentAsync).WithName("GetPayment");
        group.MapPost("/{id:guid}/capture", CapturePaymentAsync).RequireIdempotencyKey();
        group.MapPost("/{id:guid}/void", VoidPaymentAsync).RequireIdempotencyKey();
    }

    private static async Task<IResult> CreatePaymentAsync(
        CreatePaymentRequest request,
        PaymentService paymentService,
        CancellationToken cancellationToken)
    {
        var errors = Validate(request);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var payment = await paymentService.CreateAsync(
            request.OrderId,
            Money.Create(request.Amount, request.Currency),
            cancellationToken);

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

    private static async Task<IResult> CapturePaymentAsync(
        Guid id,
        PaymentService paymentService,
        CancellationToken cancellationToken) =>
        ToHttpResult(await paymentService.CaptureAsync(id, cancellationToken), id, "captured");

    private static async Task<IResult> VoidPaymentAsync(
        Guid id,
        PaymentService paymentService,
        CancellationToken cancellationToken) =>
        ToHttpResult(await paymentService.VoidAsync(id, cancellationToken), id, "voided");

    private static IResult ToHttpResult(PaymentOperationResult result, Guid paymentId, string action) => result.Status switch
    {
        PaymentOperationStatus.Ok => Results.Ok(ToResponse(result.Payment!)),
        PaymentOperationStatus.NotFound => Results.NotFound(),
        PaymentOperationStatus.NotAllowed => Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "The payment's current status does not allow this action.",
            detail: $"Payment {paymentId} is {result.Payment!.Status} and cannot be {action}."),
        PaymentOperationStatus.Conflict => Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            type: PaymentProblemTypes.ConcurrencyConflict,
            title: "The payment was changed by another request.",
            detail: $"Payment {paymentId} was changed while this request was processed. Reload it and try again."),
        _ => throw new InvalidOperationException($"Unexpected payment operation result: {result.Status}."),
    };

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
        new(
            payment.Id,
            payment.OrderId,
            payment.Status.ToString(),
            payment.Amount.Amount,
            payment.Amount.Currency,
            payment.ProviderReference,
            payment.CreatedAt);
}
