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

            // Sequence gives the order; the database does not promise any row order by itself.
            int[] expectedSequences = [1, 2, 3, 4];
            PaymentStatus[] expectedStatuses =
                [PaymentStatus.Created, PaymentStatus.Pending, PaymentStatus.Authorized, PaymentStatus.Captured];

            var history = stored.StatusChanges.OrderBy(c => c.Sequence).ToList();
            Assert.Equal(expectedSequences, history.Select(c => c.Sequence));
            Assert.Equal(expectedStatuses, history.Select(c => c.ToStatus));
            Assert.Null(history[0].FromStatus);
        }
    }

    [Fact]
    public async Task TransitionWithoutLoadedHistoryIsRejectedByTheDatabase()
    {
        var ct = TestContext.Current.CancellationToken;
        var payment = Payment.Create(Guid.NewGuid(), Money.Create(15m, "EUR"));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            db.Payments.Add(payment);
            await db.SaveChangesAsync(ct);
        }

        // Loaded WITHOUT Include: the new row gets Sequence 1 again, which the unique index rejects.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var loaded = await db.Payments.SingleAsync(p => p.Id == payment.Id, ct);

            loaded.Submit($"fake_{Guid.NewGuid():N}");
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        // The whole save was rolled back: the status did not change either.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var stored = await db.Payments.AsNoTracking().SingleAsync(p => p.Id == payment.Id, ct);
            Assert.Equal(PaymentStatus.Created, stored.Status);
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
