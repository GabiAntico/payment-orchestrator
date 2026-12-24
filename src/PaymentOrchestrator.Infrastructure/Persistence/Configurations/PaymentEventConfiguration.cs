using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class PaymentEventConfiguration : IEntityTypeConfiguration<PaymentEvent>
{
    public void Configure(EntityTypeBuilder<PaymentEvent> builder)
    {
        builder.ToTable("PaymentEvents");

        builder.HasKey(paymentEvent => paymentEvent.Id);
        builder.Property(paymentEvent => paymentEvent.Id).ValueGeneratedNever();

        // Payments are never deleted, so nothing cascades. A payment's events are read in order, by number.
        // Not a unique index: the number is already unique through the payment's concurrency check, and a
        // unique index would turn two concurrent changes into a duplicate key instead of a conflict (D-028).
        builder.HasOne<Payment>().WithMany().HasForeignKey(paymentEvent => paymentEvent.PaymentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(paymentEvent => new { paymentEvent.PaymentId, paymentEvent.Number });

        builder.Property(paymentEvent => paymentEvent.Type)
            .HasMaxLength(PaymentEvent.MaxTypeLength)
            .IsUnicode(false);

        builder.Property(paymentEvent => paymentEvent.Status)
            .HasConversion<string>()
            .HasMaxLength(PaymentConfiguration.StatusMaxLength)
            .IsUnicode(false);

        builder.ComplexProperty(paymentEvent => paymentEvent.Amount, money =>
        {
            money.Property(value => value.Amount).HasColumnName("Amount");
            money.Property(value => value.Currency).HasColumnName("Currency");
        });
        builder.ComplexProperty(paymentEvent => paymentEvent.RefundedAmount, money =>
        {
            money.Property(value => value.Amount).HasColumnName("RefundedAmount");
            money.Property(value => value.Currency).HasColumnName("RefundedCurrency");
        });

        builder.Property(paymentEvent => paymentEvent.StatusReason)
            .HasMaxLength(Payment.MaxStatusReasonLength)
            .IsUnicode(false);

        builder.Property(paymentEvent => paymentEvent.Processor)
            .HasMaxLength(Payment.MaxProcessorLength)
            .IsUnicode(false);

        builder.Property(paymentEvent => paymentEvent.Reference)
            .HasMaxLength(Payment.MaxReferenceLength)
            .IsUnicode(false);
    }
}
