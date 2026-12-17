using LedgerFlow.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Payments.Infrastructure;

internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    public const string Schema = "payments";

    public DbSet<Payment> Payments => Set<Payment>();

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
        });

        modelBuilder.Entity<PaymentStatusChange>(entity =>
        {
            entity.ToTable("payment_status_changes");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Id).ValueGeneratedNever();
            entity.Property(c => c.FromStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.ToStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.Reason).HasMaxLength(PaymentStatusChange.ReasonMaxLength);
            entity.HasIndex(c => new { c.PaymentId, c.Sequence }).IsUnique();
        });
    }
}
