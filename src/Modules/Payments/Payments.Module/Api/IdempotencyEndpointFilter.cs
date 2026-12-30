using System.Text;
using System.Text.Json;
using LedgerFlow.Payments.Infrastructure.Idempotency;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerFlow.Payments.Api;

// Makes a POST endpoint safe to retry: the first request with a given Idempotency-Key runs,
// every retry with the same key gets the same response replayed, and nothing runs twice.
// Flow: reserve the key (committed) -> run the endpoint -> store its response, or release the key.
internal sealed class IdempotencyEndpointFilter : IEndpointFilter
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeaderName = "Idempotent-Replayed";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var httpContext = context.HttpContext;
        var request = httpContext.Request;

        // 1. The key.
        var key = request.Headers[HeaderName].ToString();
        if (request.Headers[HeaderName].Count != 1
            || string.IsNullOrWhiteSpace(key)
            || key.Length > IdempotencyRecord.KeyMaxLength)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: $"A valid {HeaderName} header is required.",
                detail: $"Send one {HeaderName} header of 1 to {IdempotencyRecord.KeyMaxLength} characters, new for every new request.");
        }

        // 2. The fingerprint of this request. Model binding has already read the body;
        //    the buffering middleware in Program.cs lets us read it once more.
        var fingerprint = IdempotencyFingerprint.Compute(
            request.Method,
            request.Path + request.QueryString,
            await ReadBodyAsync(request, httpContext.RequestAborted));

        // 3. Reserve the key, or answer from what is already known about it.
        var store = httpContext.RequestServices.GetRequiredService<IdempotencyStore>();
        var reservation = await store.ReserveAsync(key, fingerprint, httpContext.RequestAborted);

        switch (reservation.Outcome)
        {
            case ReservationOutcome.Completed:
                return Replay(httpContext, reservation.Existing!);

            case ReservationOutcome.InProgress:
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: $"A request with this {HeaderName} is still being processed.",
                    detail: "Retry later. If it stays like this, check the resource's current state.");

            case ReservationOutcome.FingerprintMismatch:
                return Results.Problem(
                    statusCode: StatusCodes.Status422UnprocessableEntity,
                    title: $"This {HeaderName} was already used for a different request.",
                    detail: "Use a new key for a new request.");

            case ReservationOutcome.Reserved:
                break;

            default:
                throw new InvalidOperationException($"Unknown reservation outcome: {reservation.Outcome}.");
        }

        // From here on the key is ours. Completing or releasing it must happen even if the
        // client disconnects, so those calls do not use the request's cancellation token.
        // If anything below fails without releasing, the key stays InProgress: retries get 409,
        // never a second execution (fail safe).
        byte[] responseBody;
        try
        {
            // 4. Run the endpoint, and 5. execute its result into a buffer to capture exactly
            //    what the client receives (status, Location, body) before anything is sent.
            var result = await next(context);
            if (result is not IResult httpResult)
            {
                throw new InvalidOperationException($"{nameof(IdempotencyEndpointFilter)} supports endpoints that return IResult only.");
            }

            responseBody = await ExecuteIntoBufferAsync(httpContext, httpResult);
        }
        catch
        {
            await store.ReleaseAsync(key, CancellationToken.None);
            throw;
        }

        // 6. Store the response if a decision was made; otherwise let the client retry with the same key.
        var response = httpContext.Response;
        if (ShouldStore(response.StatusCode, responseBody))
        {
            await store.CompleteAsync(
                key,
                response.StatusCode,
                responseBody.Length == 0 ? null : Encoding.UTF8.GetString(responseBody),
                response.ContentType,
                response.Headers.Location.ToString() is { Length: > 0 } location ? location : null,
                CancellationToken.None);
        }
        else
        {
            await store.ReleaseAsync(key, CancellationToken.None);
        }

        await response.Body.WriteAsync(responseBody, httpContext.RequestAborted);
        return Results.Empty;
    }

    private static async Task<byte[]> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!request.Body.CanSeek)
        {
            throw new InvalidOperationException("Request buffering is not enabled; the idempotency fingerprint cannot read the body.");
        }

        request.Body.Position = 0;
        using var copy = new MemoryStream();
        await request.Body.CopyToAsync(copy, cancellationToken);
        request.Body.Position = 0;

        return copy.ToArray();
    }

    private static async Task<byte[]> ExecuteIntoBufferAsync(HttpContext httpContext, IResult result)
    {
        var originalBody = httpContext.Response.Body;
        using var buffer = new MemoryStream();
        httpContext.Response.Body = buffer;
        try
        {
            await result.ExecuteAsync(httpContext);
        }
        finally
        {
            httpContext.Response.Body = originalBody;
        }

        return buffer.ToArray();
    }

    // Stored and replayed: success, "not found", and "not allowed" - the request got a definite answer.
    // Released: validation errors, server errors and concurrency conflicts - nothing was decided.
    private static bool ShouldStore(int statusCode, byte[] body) => statusCode switch
    {
        >= 200 and < 300 => true,
        StatusCodes.Status404NotFound => true,
        StatusCodes.Status409Conflict => !IsConcurrencyConflict(body),
        _ => false,
    };

    private static bool IsConcurrencyConflict(byte[] body)
    {
        if (body.Length == 0)
        {
            return false;
        }

        using var problem = JsonDocument.Parse(body);
        return problem.RootElement.TryGetProperty("type", out var type)
            && type.GetString() == PaymentProblemTypes.ConcurrencyConflict;
    }

    private static IResult Replay(HttpContext httpContext, IdempotencyRecord record)
    {
        httpContext.Response.Headers[ReplayedHeaderName] = "true";
        if (record.ResponseLocation is not null)
        {
            httpContext.Response.Headers.Location = record.ResponseLocation;
        }

        var statusCode = record.ResponseStatusCode!.Value;

        // An empty body (for example a plain 404) is filled in by UseStatusCodePages, as the first time.
        return record.ResponseBody is null
            ? Results.StatusCode(statusCode)
            : Results.Text(record.ResponseBody, record.ResponseContentType, Encoding.UTF8, statusCode);
    }
}
