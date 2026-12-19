using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Reconciliation;

namespace PaymentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class ReconciliationRunConfiguration : IEntityTypeConfiguration<ReconciliationRun>
{
    public void Configure(EntityTypeBuilder<ReconciliationRun> builder)
    {
        builder.ToTable("ReconciliationRuns");

        builder.HasKey(run => run.Id);
        builder.Property(run => run.Id).ValueGeneratedNever();

        // One run per processor and day: two instances reconciling the same day at once cannot both save.
        builder.HasIndex(run => new { run.Processor, run.Day }).IsUnique();
        builder.Property(run => run.Processor).HasMaxLength(Payment.MaxProcessorLength).IsUnicode(false);

        builder.HasMany(run => run.Discrepancies).WithOne().HasForeignKey(discrepancy => discrepancy.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(run => run.Discrepancies).HasField("discrepancies").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class DiscrepancyConfiguration : IEntityTypeConfiguration<Discrepancy>
{
    private const int KindMaxLength = 30;

    public void Configure(EntityTypeBuilder<Discrepancy> builder)
    {
        builder.ToTable("ReconciliationDiscrepancies");

        builder.HasKey(discrepancy => discrepancy.Id);
        builder.Property(discrepancy => discrepancy.Id).ValueGeneratedNever();

        // A merchant's discrepancies, for the results API (plan PR 12e).
        builder.HasIndex(discrepancy => discrepancy.MerchantId);

        builder.Property(discrepancy => discrepancy.Kind).HasConversion<string>().HasMaxLength(KindMaxLength).IsUnicode(false);
        builder.Property(discrepancy => discrepancy.Operation).HasConversion<string>().HasMaxLength(KindMaxLength).IsUnicode(false);
        builder.Property(discrepancy => discrepancy.OurStatus)
            .HasConversion<string>()
            .HasMaxLength(PaymentConfiguration.StatusMaxLength)
            .IsUnicode(false);
    }
}
