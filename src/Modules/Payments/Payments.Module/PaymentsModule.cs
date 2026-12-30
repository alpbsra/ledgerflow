using LedgerFlow.Payments.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using LedgerFlow.Payments.Api;
using Microsoft.Extensions.Options;
using LedgerFlow.Payments.Application;
using LedgerFlow.Payments.Infrastructure.Idempotency;

namespace LedgerFlow.Payments;

public static class PaymentsModule
{
    public static IServiceCollection AddPaymentsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<PaymentsDatabaseOptions>()
            .Bind(configuration.GetSection(PaymentsDatabaseOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddDbContext<PaymentsDbContext>((serviceProvider, options) =>
        {
            var databaseOptions = serviceProvider.GetRequiredService<IOptions<PaymentsDatabaseOptions>>().Value;

            options.UseNpgsql(
                databaseOptions.ConnectionString,
                npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", PaymentsDbContext.Schema));
        });
        services.AddSingleton<IPaymentProvider, FakePaymentProvider>();
        services.AddScoped<PaymentService>();
        services.AddScoped<IdempotencyStore>();
        return services;
    }

    public static IEndpointRouteBuilder MapPaymentsEndpoints(
        this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/payments").WithTags("Payments");

        group.MapGet("/ping", () => Results.Ok(new { module = "payments", status = "alive" }));
        PaymentEndpoints.Map(group);

        var providerGroup = app.MapGroup("/payment-provider").WithTags("Payment provider");
        ProviderCallbackEndpoints.Map(providerGroup);

        return app;
    }

    public static async Task MigratePaymentsDatabaseAsync(
    this IServiceProvider services,
    CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
