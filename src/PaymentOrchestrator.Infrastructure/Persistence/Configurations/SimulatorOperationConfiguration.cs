using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentOrchestrator.Infrastructure.Processors;

namespace PaymentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class SimulatorOperationConfiguration : IEntityTypeConfiguration<SimulatorOperation>
{
    private const int KindMaxLength = 20;

    public void Configure(EntityTypeBuilder<SimulatorOperation> builder)
    {
        // The simulated processors' own records (D-032): no foreign key to the orchestrator's tables, as
        // between two systems.
        builder.ToTable("SimulatorOperations");

        builder.HasKey(operation => operation.Id);
        builder.Property(operation => operation.Id).ValueGeneratedNever();

        // Each operation happens once: a repeated request finds it. The key is never null, because a
        // unique index treats nulls differently on each provider.
        builder.HasIndex(operation => new { operation.Processor, operation.AuthorizationId, operation.Kind, operation.Key }).IsUnique();

        // The settlement files read a processor's operations by day (plan PR 12b).
        builder.HasIndex(operation => new { operation.Processor, operation.OccurredAt });

        builder.Property(operation => operation.Processor).HasMaxLength(SimulatorOperation.MaxProcessorLength).IsUnicode(false);
        builder.Property(operation => operation.Kind).HasConversion<string>().HasMaxLength(KindMaxLength).IsUnicode(false);
        builder.Property(operation => operation.Key).HasMaxLength(SimulatorOperation.MaxKeyLength).IsUnicode(false);
        builder.Property(operation => operation.Reason).HasMaxLength(SimulatorOperation.MaxReasonLength).IsUnicode(false);
        builder.Property(operation => operation.Fault).HasConversion<string>().HasMaxLength(KindMaxLength).IsUnicode(false);
    }
}
