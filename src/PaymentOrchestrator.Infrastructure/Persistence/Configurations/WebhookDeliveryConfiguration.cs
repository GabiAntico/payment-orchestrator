using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentOrchestrator.Domain.Merchants;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Webhooks;

namespace PaymentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class WebhookDeliveryConfiguration : IEntityTypeConfiguration<WebhookDelivery>
{
    private const int StatusMaxLength = 20;

    public void Configure(EntityTypeBuilder<WebhookDelivery> builder)
    {
        builder.ToTable("WebhookDeliveries");

        builder.HasKey(delivery => delivery.Id);
        builder.Property(delivery => delivery.Id).ValueGeneratedNever();

        // One delivery per event: the merchant has one endpoint (D-029). Nothing is deleted, so nothing cascades.
        builder.HasOne<PaymentEvent>().WithOne().HasForeignKey<WebhookDelivery>(delivery => delivery.EventId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Merchant>().WithMany().HasForeignKey(delivery => delivery.MerchantId).OnDelete(DeleteBehavior.Restrict);

        // The delivery job's query: the pending deliveries due, oldest first.
        builder.HasIndex(delivery => new { delivery.Status, delivery.NextAttemptAt });

        builder.Property(delivery => delivery.Status)
            .HasConversion<string>()
            .HasMaxLength(StatusMaxLength)
            .IsUnicode(false);

        builder.Property(delivery => delivery.LastError).HasMaxLength(WebhookDelivery.MaxErrorLength);

        // Two workers that read the same delivery cannot both claim it (D-030).
        builder.Property<int>(PaymentOrchestratorDbContext.VersionProperty).IsConcurrencyToken();
    }
}
