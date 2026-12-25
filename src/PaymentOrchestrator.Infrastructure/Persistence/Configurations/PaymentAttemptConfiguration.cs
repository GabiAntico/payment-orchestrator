using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class PaymentAttemptConfiguration : IEntityTypeConfiguration<PaymentAttempt>
{
    // The longest outcome name, Unavailable, has 11 characters.
    private const int OutcomeMaxLength = 20;

    public void Configure(EntityTypeBuilder<PaymentAttempt> builder)
    {
        builder.ToTable("PaymentAttempts");

        builder.HasKey(attempt => attempt.Id);
        builder.Property(attempt => attempt.Id).ValueGeneratedNever();

        builder.Property(attempt => attempt.Processor).HasMaxLength(Payment.MaxProcessorLength).IsUnicode(false);
        builder.Property(attempt => attempt.Outcome).HasConversion<string>().HasMaxLength(OutcomeMaxLength).IsUnicode(false);
        builder.Property(attempt => attempt.Reason).HasMaxLength(Payment.MaxStatusReasonLength).IsUnicode(false);
        builder.Property(attempt => attempt.ProcessorPaymentId).HasMaxLength(Payment.MaxProcessorPaymentIdLength).IsUnicode(false);

        builder.HasIndex("PaymentId", nameof(PaymentAttempt.Number)).IsUnique();
    }
}
