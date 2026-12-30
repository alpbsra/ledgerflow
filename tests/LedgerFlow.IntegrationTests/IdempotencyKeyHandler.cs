namespace LedgerFlow.IntegrationTests;

// Gives every POST without an Idempotency-Key a new one, as a well-behaved client would.
// Tests that are about idempotency itself set the header explicitly, and this handler leaves it alone.
internal sealed class IdempotencyKeyHandler : DelegatingHandler
{
    private const string HeaderName = "Idempotency-Key";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method == HttpMethod.Post && !request.Headers.Contains(HeaderName))
        {
            request.Headers.Add(HeaderName, Guid.NewGuid().ToString());
        }

        return base.SendAsync(request, cancellationToken);
    }
}
