using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaymentOrchestrator.Domain.Merchants;

namespace PaymentOrchestrator.Infrastructure.Persistence.Configurations;

internal sealed class PanelUserConfiguration : IEntityTypeConfiguration<PanelUser>
{
    public void Configure(EntityTypeBuilder<PanelUser> builder)
    {
        builder.ToTable("PanelUsers");

        builder.HasKey(user => user.Id);
        builder.Property(user => user.Id).ValueGeneratedNever();

        // One account per email, across merchants: sign-in finds the user by it.
        builder.Property(user => user.Email).HasMaxLength(PanelUser.MaxEmailLength);
        builder.HasIndex(user => user.Email).IsUnique();

        builder.Property(user => user.PasswordHash).HasMaxLength(PanelUser.MaxPasswordHashLength).IsUnicode(false);

        builder.HasOne<Merchant>().WithMany().HasForeignKey(user => user.MerchantId).OnDelete(DeleteBehavior.Restrict);
    }
}
