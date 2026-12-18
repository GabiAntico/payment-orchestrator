using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentOrchestrator.Domain.Merchants;
using PaymentOrchestrator.Domain.Webhooks;

namespace PaymentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class WebhookEndpointConfiguration : IEntityTypeConfiguration<WebhookEndpoint>
{
    // "whsec_" and 32 bytes in base64 are 50 characters.
    private const int SecretMaxLength = 100;

    public void Configure(EntityTypeBuilder<WebhookEndpoint> builder)
    {
        builder.ToTable("WebhookEndpoints");

        builder.HasKey(endpoint => endpoint.Id);
        builder.Property(endpoint => endpoint.Id).ValueGeneratedNever();

        // One endpoint per merchant. Merchants are never deleted, so nothing cascades.
        builder.HasOne<Merchant>().WithMany().HasForeignKey(endpoint => endpoint.MerchantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(endpoint => endpoint.MerchantId).IsUnique();

        // AbsoluteUri is ASCII: international names are in punycode, other characters percent-encoded.
        builder.Property(endpoint => endpoint.Url)
            .HasMaxLength(WebhookEndpoint.MaxUrlLength)
            .IsUnicode(false);

        builder.Property(endpoint => endpoint.Secret)
            .HasMaxLength(SecretMaxLength)
            .IsUnicode(false);

        // Two requests changing the same endpoint cannot both win (D-020).
        builder.Property<int>(PaymentOrchestratorDbContext.VersionProperty).IsConcurrencyToken();
    }
}
