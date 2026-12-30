namespace LedgerFlow.Payments.Infrastructure.Idempotency;

// One client-supplied Idempotency-Key and what happened to the request that first used it.
internal sealed class IdempotencyRecord
{
    public const int KeyMaxLength = 255;
    public const int FingerprintLength = 64;     // SHA-256 as hex
    public const int LocationMaxLength = 2048;
    public const int ContentTypeMaxLength = 100;

    // Used by EF Core only.
    private IdempotencyRecord()
    {
    }

    public static TimeSpan Lifetime { get; } = TimeSpan.FromHours(24);

    public string Key { get; private set; } = null!;

    public string RequestFingerprint { get; private set; } = null!;

    public IdempotencyStatus Status { get; private set; }

    public int? ResponseStatusCode { get; private set; }

    public string? ResponseBody { get; private set; }

    public string? ResponseContentType { get; private set; }

    // The Location header of a 201 response, so that a replay returns it too.
    public string? ResponseLocation { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public static IdempotencyRecord Reserve(string key, string requestFingerprint, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestFingerprint);

        return new IdempotencyRecord
        {
            Key = key,
            RequestFingerprint = requestFingerprint,
            Status = IdempotencyStatus.InProgress,
            CreatedAt = now,
        };
    }

    public bool IsExpired(DateTimeOffset now) => CreatedAt + Lifetime <= now;

    // An expired key may be used again: it starts over as a new reservation.
    public void Restart(string requestFingerprint, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestFingerprint);

        RequestFingerprint = requestFingerprint;
        Status = IdempotencyStatus.InProgress;
        ResponseStatusCode = null;
        ResponseBody = null;
        ResponseContentType = null;
        ResponseLocation = null;
        CreatedAt = now;
        CompletedAt = null;
    }

    public void Complete(int statusCode, string? body, string? contentType, string? location, DateTimeOffset now)
    {
        if (Status != IdempotencyStatus.InProgress)
        {
            throw new InvalidOperationException($"Idempotency key '{Key}' is already completed.");
        }

        Status = IdempotencyStatus.Completed;
        ResponseStatusCode = statusCode;
        ResponseBody = body;
        ResponseContentType = contentType;
        ResponseLocation = location;
        CompletedAt = now;
    }
}
