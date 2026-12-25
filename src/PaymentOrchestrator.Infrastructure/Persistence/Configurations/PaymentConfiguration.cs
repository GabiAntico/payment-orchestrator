using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Merchants;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    // The longest status name, PartiallyRefunded, has 17 characters.
    internal const int StatusMaxLength = 20;

    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("Payments");

        builder.HasKey(payment => payment.Id);
        builder.Property(payment => payment.Id).ValueGeneratedNever();

        // Merchants are never deleted, so nothing cascades.
        builder.HasOne<Merchant>().WithMany().HasForeignKey(payment => payment.MerchantId).OnDelete(DeleteBehavior.Restrict);

        // Every query filters by merchant, and the payments list pages newest first (D-038): this index serves
        // both, so the foreign key needs no index of its own.
        builder.HasIndex(payment => new { payment.MerchantId, payment.CreatedAt, payment.Id });

        // Money is a complex type: its amount and currency are columns of the payment's own row.
        builder.ComplexProperty(payment => payment.Amount, money => MapMoney(money, "Amount", "Currency"));
        builder.ComplexProperty(payment => payment.RefundedAmount, money => MapMoney(money, "RefundedAmount", "RefundedCurrency"));

        builder.Property(payment => payment.PaymentMethodToken)
            .HasMaxLength(Payment.MaxPaymentMethodTokenLength)
            .IsUnicode(false);

        // Stored by name: readable in SQL, and reordering the enum cannot change stored data.
        builder.Property(payment => payment.Status)
            .HasConversion<string>()
            .HasMaxLength(StatusMaxLength)
            .IsUnicode(false);

        // The expiry job looks for Authorized payments by expiry time.
        builder.HasIndex(payment => new { payment.Status, payment.AuthorizationExpiresAt });

        builder.Property(payment => payment.Processor)
            .HasMaxLength(Payment.MaxProcessorLength)
            .IsUnicode(false);

        // The merchant's own id, such as an order number (D-054): looked up exactly, within the merchant.
        builder.Property(payment => payment.Reference)
            .HasMaxLength(Payment.MaxReferenceLength)
            .IsUnicode(false);
        builder.HasIndex(payment => new { payment.MerchantId, payment.Reference });

        // The id the payment's processor knows the authorization by: its latest attempt's id (D-025).
        builder.HasIndex(payment => payment.ProcessorReference);

        builder.Property(payment => payment.StatusReason)
            .HasMaxLength(Payment.MaxStatusReasonLength)
            .IsUnicode(false);

        // Two requests changing the same payment (a capture and a void) cannot both win (D-020).
        builder.Property<int>(PaymentOrchestratorDbContext.VersionProperty).IsConcurrencyToken();

        // A refund belongs to its payment: it is saved and loaded with it, through the private list.
        builder.HasMany(payment => payment.Refunds)
            .WithOne()
            .HasForeignKey("PaymentId")
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(payment => payment.Refunds).UsePropertyAccessMode(PropertyAccessMode.Field);

        // The attempts belong to their payment too; numbered from 1, once each.
        builder.HasMany(payment => payment.Attempts)
            .WithOne()
            .HasForeignKey("PaymentId")
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(payment => payment.Attempts).UsePropertyAccessMode(PropertyAccessMode.Field);

        // The latest attempt's.
        builder.Ignore(payment => payment.ProcessorPaymentId);

        // Saved by the unit of work as PaymentEvents rows, not as a relationship (D-028).
        builder.Ignore(payment => payment.NewEvents);
    }

    // The currency is stored as its ISO 4217 numeric code, the enum's value (D-018).
    private static void MapMoney(ComplexPropertyBuilder<Money> money, string amountColumn, string currencyColumn)
    {
        money.Property(value => value.Amount).HasColumnName(amountColumn);
        money.Property(value => value.Currency).HasColumnName(currencyColumn);
    }
}
