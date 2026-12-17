using LedgerFlow.Payments.Domain;
using LedgerFlow.Payments.Infrastructure;
using LedgerFlow.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerFlow.IntegrationTests;

[Collection("api")]
public sealed class PaymentPersistenceTests(LedgerFlowFactory factory)
{
    [Fact]
    public async Task PaymentLifecycleAndHistoryRoundTripThroughTheDatabase()
    {
        var ct = TestContext.Current.CancellationToken;
        var providerReference = $"fake_{Guid.NewGuid():N}";
        var payment = Payment.Create(Guid.NewGuid(), Money.Create(42.50m, "EUR"));

        // 1. Save the new payment (with its creation history row).
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            db.Payments.Add(payment);
            await db.SaveChangesAsync(ct);
        }

        // 2. Load it in a new context, move it on, save again.
        //    New history rows on an already-saved payment must be inserted, not updated.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var loaded = await db.Payments
                .Include(p => p.StatusChanges)
                .SingleAsync(p => p.Id == payment.Id, ct);

            loaded.Submit(providerReference);
            loaded.MarkAuthorized();
            loaded.Capture();
            await db.SaveChangesAsync(ct);
        }

        // 3. Read it back in a third context.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var stored = await db.Payments
                .AsNoTracking()
                .Include(p => p.StatusChanges)
                .SingleAsync(p => p.Id == payment.Id, ct);

            Assert.Equal(PaymentStatus.Captured, stored.Status);
            Assert.Equal(providerReference, stored.ProviderReference);
            Assert.Equal(42.50m, stored.Amount.Amount);
            Assert.Equal(4, stored.StatusChanges.Count);

            // Walk the chain from the creation row, so the check does not depend on row order.
            var expectedChain = new PaymentStatus?[]
            {
                null, PaymentStatus.Created, PaymentStatus.Pending, PaymentStatus.Authorized, PaymentStatus.Captured
            };

            for (var i = 0; i < expectedChain.Length - 1; i++)
            {
                var step = Assert.Single(stored.StatusChanges, c => c.FromStatus == expectedChain[i]);
                Assert.Equal(expectedChain[i + 1], step.ToStatus);
            }
        }
    }

    [Fact]
    public async Task ProviderReferenceMustBeUnique()
    {
        var ct = TestContext.Current.CancellationToken;
        var providerReference = $"fake_{Guid.NewGuid():N}";

        var first = Payment.Create(Guid.NewGuid(), Money.Create(10m, "EUR"));
        first.Submit(providerReference);
        var second = Payment.Create(Guid.NewGuid(), Money.Create(20m, "EUR"));
        second.Submit(providerReference);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();

        db.Payments.Add(first);
        await db.SaveChangesAsync(ct);

        db.Payments.Add(second);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
    }
}
