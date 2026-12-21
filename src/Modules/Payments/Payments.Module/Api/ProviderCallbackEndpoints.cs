using LedgerFlow.Payments.Application;
using LedgerFlow.Payments.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace LedgerFlow.Payments.Api;

// Called by the payment provider, not by clients. Kept apart from /payments because it has
// a different caller, a different data format and.
internal static class ProviderCallbackEndpoints
{
    private static readonly Dictionary<string, ProviderOutcome> Outcomes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["authorized"] = ProviderOutcome.Authorized,
        ["failed"] = ProviderOutcome.Failed,
    };

    public static void Map(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapPost("/callbacks", HandleCallbackAsync);
    }

    // Providers retry a callback until they get a 2xx answer. Duplicates and moves that are no longer
    // valid are therefore answered with 200 (the service logs them as ignored); only an unknown
    // reference gets 404, and a malformed body gets 400.
    private static async Task<IResult> HandleCallbackAsync(
        ProviderCallbackRequest request,
        PaymentService paymentService,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.ProviderReference))
        {
            errors[nameof(request.ProviderReference)] = ["Provider reference is required."];
        }

        ProviderOutcome outcome = default;
        var knownOutcome = request.Outcome is not null && Outcomes.TryGetValue(request.Outcome, out outcome);
        if (!knownOutcome)
        {
            errors[nameof(request.Outcome)] = ["Outcome must be 'authorized' or 'failed'."];
        }

        if (knownOutcome && outcome == ProviderOutcome.Failed && string.IsNullOrWhiteSpace(request.Reason))
        {
            errors[nameof(request.Reason)] = ["A reason is required when the outcome is 'failed'."];
        }

        if (request.Reason is { Length: > PaymentStatusChange.ReasonMaxLength })
        {
            errors[nameof(request.Reason)] = [$"Reason cannot be longer than {PaymentStatusChange.ReasonMaxLength} characters."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var result = await paymentService.ApplyProviderResultAsync(
            request.ProviderReference!,
            outcome,
            request.Reason,
            cancellationToken);

        return result.Status == PaymentOperationStatus.NotFound ? Results.NotFound() : Results.Ok();
    }
}
