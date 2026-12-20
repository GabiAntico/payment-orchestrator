using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentOrchestrator.Domain.Merchants;
using PaymentOrchestrator.Domain.Routing;

namespace PaymentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class MerchantRoutingConfiguration : IEntityTypeConfiguration<MerchantRouting>
{
    public void Configure(EntityTypeBuilder<MerchantRouting> builder)
    {
        builder.ToTable("MerchantRoutings");

        // One row per merchant, so the rules are replaced in one UPDATE (D-024).
        builder.HasKey(routing => routing.MerchantId);
        builder.HasOne<Merchant>().WithOne().HasForeignKey<MerchantRouting>(routing => routing.MerchantId)
            .OnDelete(DeleteBehavior.Restrict);

        // The ordered rules as one JSON document: they are always read and replaced together.
        // Mapped through the private list, so the rules change only through the class; the public
        // property is a read-only view of it.
        builder.Ignore(routing => routing.Rules);
        builder.ComplexCollection<List<RoutingRule>, RoutingRule>("rules", rules => rules.ToJson("Rules"));

        // Two requests replacing the rules at once: one of them gets a conflict (D-020, D-024). Mapped to the
        // class's property, not a shadow one, so clients can see the rules' revision (D-041).
        builder.Property(routing => routing.Version).HasColumnName(PaymentOrchestratorDbContext.VersionProperty).IsConcurrencyToken();
    }
}
