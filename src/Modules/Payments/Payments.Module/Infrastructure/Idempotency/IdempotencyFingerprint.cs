using System.Security.Cryptography;
using System.Text;

namespace LedgerFlow.Payments.Infrastructure.Idempotency;

// Identifies "the same request": same method, same path and query, byte-for-byte the same body.
// A client that reuses a key for anything else gets 422 instead of someone else's stored response.
internal static class IdempotencyFingerprint
{
    public static string Compute(string method, string pathAndQuery, ReadOnlySpan<byte> body)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentNullException.ThrowIfNull(pathAndQuery);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(method.ToUpperInvariant()));
        hash.AppendData("\n"u8);
        hash.AppendData(Encoding.UTF8.GetBytes(pathAndQuery));
        hash.AppendData("\n"u8);
        hash.AppendData(body);

        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
