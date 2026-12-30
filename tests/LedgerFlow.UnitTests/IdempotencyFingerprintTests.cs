using LedgerFlow.Payments.Infrastructure.Idempotency;

namespace LedgerFlow.UnitTests;

public sealed class IdempotencyFingerprintTests
{
    [Fact]
    public void SameRequestGivesTheSameFingerprint()
    {
        var first = IdempotencyFingerprint.Compute("POST", "/payments", """{"amount":10}"""u8);
        var second = IdempotencyFingerprint.Compute("POST", "/payments", """{"amount":10}"""u8);

        Assert.Equal(first, second);
        Assert.Equal(64, first.Length);
    }

    [Fact]
    public void MethodNameCaseDoesNotMatter()
    {
        Assert.Equal(
            IdempotencyFingerprint.Compute("POST", "/payments", """{}"""u8),
            IdempotencyFingerprint.Compute("post", "/payments", """{}"""u8));
    }

    [Fact]
    public void DifferentBodyGivesADifferentFingerprint()
    {
        Assert.NotEqual(
            IdempotencyFingerprint.Compute("POST", "/payments", """{"amount":10}"""u8),
            IdempotencyFingerprint.Compute("POST", "/payments", """{"amount":11}"""u8));
    }

    [Fact]
    public void DifferentPathGivesADifferentFingerprint()
    {
        Assert.NotEqual(
            IdempotencyFingerprint.Compute("POST", "/payments/1/capture", []),
            IdempotencyFingerprint.Compute("POST", "/payments/1/void", []));
    }

    [Fact]
    public void BodyIsComparedByteForByte()
    {
        // Same JSON meaning, different spacing: treated as a different request (documented in ADR 0006).
        Assert.NotEqual(
            IdempotencyFingerprint.Compute("POST", "/payments", """{"amount":10}"""u8),
            IdempotencyFingerprint.Compute("POST", "/payments", """{ "amount": 10 }"""u8));
    }
}
