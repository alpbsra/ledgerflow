using LedgerFlow.Payments.Application;
using LedgerFlow.Payments.Domain;
using LedgerFlow.Payments.Infrastructure;
using LedgerFlow.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LedgerFlow.IntegrationTests;

// Races are reproduced deterministically: an EF interceptor commits a competing change
// through a second context right before the service saves, every time, on purpose.
[Collection("api")]
public sealed class PaymentConcurrencyTests(LedgerFlowFactory factory)
{
    [Fact]
    public async Task StaleCopyOfAPaymentCannotBeSaved()
    {
        var ct = TestContext.Current.CancellationToken;
        var paymentId = await CreateAuthorizedPaymentAsync(ct);

        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var dbA = scopeA.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var dbB = scopeB.ServiceProvider.GetRequiredService<PaymentsDbContext>();

        // Both load the same version of the payment.
        var copyA = await dbA.Payments.SingleAsync(p => p.Id == paymentId, ct);
        var copyB = await dbB.Payments.SingleAsync(p => p.Id == paymentId, ct);

        // Changed through EF's entry API so that only the payment row is updated (no history insert):
        // this test is about the version check alone.
        dbA.Entry(copyA).Property(p => p.Status).CurrentValue = PaymentStatus.Captured;
        await dbA.SaveChangesAsync(ct);

        dbB.Entry(copyB).Property(p => p.Status).CurrentValue = PaymentStatus.Voided;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => dbB.SaveChangesAsync(ct));
    }

    [Fact]
    public async Task VoidThatLosesARaceToCaptureIsNotAllowed()
    {
        var ct = TestContext.Current.CancellationToken;
        var paymentId = await CreateAuthorizedPaymentAsync(ct);

        var interceptor = new CompetingChangeInterceptor(
            times: 1,
            competingChange: token => CaptureInAnotherRequestAsync(paymentId, token));
        await using var db = CreateContext(interceptor);
        var service = CreateService(db);

        var result = await service.VoidAsync(paymentId, ct);

        Assert.Equal(1, interceptor.CompetingChanges);
        Assert.Equal(PaymentOperationStatus.NotAllowed, result.Status);

        var stored = await LoadAsync(paymentId, ct);
        Assert.Equal(PaymentStatus.Captured, stored.Status);
        Assert.Equal(4, stored.StatusChanges.Count);
    }

    [Fact]
    public async Task PaymentChangedOnEveryAttemptReturnsConflict()
    {
        var ct = TestContext.Current.CancellationToken;
        var paymentId = await CreateAuthorizedPaymentAsync(ct);

        var interceptor = new CompetingChangeInterceptor(
            times: int.MaxValue,
            competingChange: token => TouchPaymentAsync(paymentId, token));
        await using var db = CreateContext(interceptor);
        var service = CreateService(db);

        var result = await service.CaptureAsync(paymentId, ct);

        Assert.Equal(PaymentOperationStatus.Conflict, result.Status);
        Assert.Equal(2, interceptor.CompetingChanges);

        var stored = await LoadAsync(paymentId, ct);
        Assert.Equal(PaymentStatus.Authorized, stored.Status);
        Assert.Equal(3, stored.StatusChanges.Count);
    }

    [Fact]
    public async Task ProviderResultIsAppliedAfterOneConflict()
    {
        var ct = TestContext.Current.CancellationToken;
        var payment = await CreatePendingPaymentAsync(ct);

        var interceptor = new CompetingChangeInterceptor(
            times: 1,
            competingChange: token => TouchPaymentAsync(payment.Id, token));
        await using var db = CreateContext(interceptor);
        var service = CreateService(db);

        var result = await service.ApplyProviderResultAsync(
            payment.ProviderReference!, ProviderOutcome.Authorized, reason: null, ct);

        Assert.Equal(1, interceptor.CompetingChanges);
        Assert.Equal(PaymentOperationStatus.Ok, result.Status);
        Assert.Equal(PaymentStatus.Authorized, (await LoadAsync(payment.Id, ct)).Status);
    }

    private async Task<Payment> CreatePendingPaymentAsync(CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<PaymentService>();
        return await service.CreateAsync(Guid.NewGuid(), Money.Create(30m, "EUR"), ct);
    }

    private async Task<Guid> CreateAuthorizedPaymentAsync(CancellationToken ct)
    {
        var payment = await CreatePendingPaymentAsync(ct);

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<PaymentService>();
        var result = await service.ApplyProviderResultAsync(
            payment.ProviderReference!, ProviderOutcome.Authorized, reason: null, ct);
        Assert.Equal(PaymentOperationStatus.Ok, result.Status);

        return payment.Id;
    }

    // A real competing request: its own scope, context and service, without the interceptor.
    private async Task CaptureInAnotherRequestAsync(Guid paymentId, CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<PaymentService>();
        var result = await service.CaptureAsync(paymentId, ct);
        Assert.Equal(PaymentOperationStatus.Ok, result.Status);
    }

    // Changes nothing visible but gives the row a new version (xmin), like any concurrent write would.
    private async Task TouchPaymentAsync(Guid paymentId, CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE payments.payments SET "Status" = "Status" WHERE "Id" = {paymentId}""", ct);
    }

    private async Task<Payment> LoadAsync(Guid paymentId, CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        return await db.Payments
            .AsNoTracking()
            .Include(p => p.StatusChanges)
            .SingleAsync(p => p.Id == paymentId, ct);
    }

    private PaymentsDbContext CreateContext(CompetingChangeInterceptor interceptor)
    {
        var connectionString = factory.Services
            .GetRequiredService<IOptions<PaymentsDatabaseOptions>>().Value.ConnectionString;

        var options = new DbContextOptionsBuilder<PaymentsDbContext>()
            .UseNpgsql(connectionString)
            .AddInterceptors(interceptor)
            .Options;

        return new PaymentsDbContext(options);
    }

    private static PaymentService CreateService(PaymentsDbContext db) =>
        new(new FakePaymentProvider(), db, NullLogger<PaymentService>.Instance);

    // Runs a competing change just before EF sends the service's own SQL.
    private sealed class CompetingChangeInterceptor(int times, Func<CancellationToken, Task> competingChange)
        : SaveChangesInterceptor
    {
        public int CompetingChanges { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (CompetingChanges < times)
            {
                CompetingChanges++;
                await competingChange(cancellationToken);
            }

            return result;
        }
    }
}
