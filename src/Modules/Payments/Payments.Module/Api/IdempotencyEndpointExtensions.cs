using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace LedgerFlow.Payments.Api;

internal static class IdempotencyEndpointExtensions
{
    public static RouteHandlerBuilder RequireIdempotencyKey(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter<IdempotencyEndpointFilter>();
}
