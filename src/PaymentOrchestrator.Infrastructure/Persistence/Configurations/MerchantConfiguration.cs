using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentOrchestrator.Domain.Merchants;

namespace PaymentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class MerchantConfiguration : IEntityTypeConfiguration<Merchant>
{
    public void Configure(EntityTypeBuilder<Merchant> builder)
    {
        builder.ToTable("Merchants");

        builder.HasKey(merchant => merchant.Id);
        // The domain creates the id (a version 7 GUID); the database never generates it.
        builder.Property(merchant => merchant.Id).ValueGeneratedNever();

        builder.Property(merchant => merchant.Name).HasMaxLength(Merchant.MaxNameLength);

        builder.Property(merchant => merchant.ApiKeyHash)
            .HasMaxLength(ApiKey.HashLength)
            .IsFixedLength()
            .IsUnicode(false);
        // Every authenticated request looks the merchant up by this hash.
        builder.HasIndex(merchant => merchant.ApiKeyHash).IsUnique();

        builder.Property(merchant => merchant.ApiKeyHint)
            .HasMaxLength(ApiKey.HintLength)
            .IsUnicode(false);
    }
}
