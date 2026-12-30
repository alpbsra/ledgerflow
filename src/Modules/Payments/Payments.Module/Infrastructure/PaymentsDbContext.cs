using LedgerFlow.Payments.Domain;
using LedgerFlow.Payments.Infrastructure.Idempotency;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Payments.Infrastructure;

internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    public const string Schema = "payments";

    // Named so the payment service can recognise a race on the history sequence (unique violation).
    public const string StatusChangeSequenceIndexName = "IX_payment_status_changes_PaymentId_Sequence";

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Payment>(entity =>
        {
            entity.ToTable("payments");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).ValueGeneratedNever();
            entity.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
            entity.ComplexProperty(p => p.Amount, money =>
            {
                money.Property(m => m.Amount).HasColumnName("Amount").HasPrecision(18, 2);
                money.Property(m => m.Currency).HasColumnName("Currency").HasMaxLength(3);
            });
            entity.Property(p => p.ProviderReference).HasMaxLength(Payment.ProviderReferenceMaxLength);
            entity.HasIndex(p => p.OrderId);
            entity.HasIndex(p => p.ProviderReference).IsUnique();
            entity.HasMany(p => p.StatusChanges)
                .WithOne()
                .HasForeignKey(c => c.PaymentId)
                .OnDelete(DeleteBehavior.Restrict);

            // Optimistic concurrency: a shadow property mapped by Npgsql to the xmin system column.
            // Every UPDATE of a payment then checks that the row has not changed since it was loaded.
            entity.Property<uint>("Version").IsRowVersion();
        });

        modelBuilder.Entity<PaymentStatusChange>(entity =>
        {
            entity.ToTable("payment_status_changes");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Id).ValueGeneratedNever();
            entity.Property(c => c.FromStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.ToStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.Reason).HasMaxLength(PaymentStatusChange.ReasonMaxLength);
            entity.HasIndex(c => new { c.PaymentId, c.Sequence })
                .IsUnique()
                .HasDatabaseName(StatusChangeSequenceIndexName);
        });

        modelBuilder.Entity<IdempotencyRecord>(entity =>
        {
            entity.ToTable("idempotency_keys");
            entity.HasKey(r => r.Key);
            entity.Property(r => r.Key).HasMaxLength(IdempotencyRecord.KeyMaxLength);
            entity.Property(r => r.RequestFingerprint).HasMaxLength(IdempotencyRecord.FingerprintLength);
            entity.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(r => r.ResponseLocation).HasMaxLength(IdempotencyRecord.LocationMaxLength);
            entity.Property(r => r.ResponseContentType).HasMaxLength(IdempotencyRecord.ContentTypeMaxLength);

            // Two requests restarting the same expired key: only one may win (see IdempotencyStore).
            entity.Property<uint>("Version").IsRowVersion();
        });
    }
}
