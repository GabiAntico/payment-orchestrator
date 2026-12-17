using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentOrchestrator.Domain.Merchants;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    // The request hash is a SHA-256 in hexadecimal.
    private const int RequestHashLength = SHA256.HashSizeInBytes * 2;

    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("IdempotencyKeys");

        // One row per merchant and key. This unique key is what stops two concurrent requests with
        // the same key: the second insert fails (D-019).
        builder.HasKey(record => new { record.MerchantId, record.Key });
        builder.Property(record => record.Key)
            .HasMaxLength(IdempotencyRecord.MaxKeyLength)
            .IsUnicode(false);

        builder.Property(record => record.RequestHash)
            .HasMaxLength(RequestHashLength)
            .IsFixedLength()
            .IsUnicode(false);

        // Completing a key updates it only if it is still unfinished, so of two requests completing the
        // same key (a slow original and the retry that recovered it) only one wins (D-019).
        builder.Property(record => record.CompletedAt).IsConcurrencyToken();

        builder.HasOne<Merchant>().WithMany().HasForeignKey(record => record.MerchantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Payment>().WithMany().HasForeignKey(record => record.PaymentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PaymentRefund>().WithMany().HasForeignKey(record => record.RefundId).OnDelete(DeleteBehavior.Restrict);
    }
}
