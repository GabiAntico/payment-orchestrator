using PaymentOrchestrator.Domain.Merchants;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Domain.Merchants;

public class PanelUserTests
{
    private const string Hash = "AQAAAAIAAYagAAAAEExampleHashForTests";

    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_email_is_kept_trimmed_and_in_lowercase()
    {
        var merchantId = Guid.CreateVersion7();

        var user = PanelUser.Create(merchantId, "  Ana.Perez@Example.COM ", Hash, Now);

        user.Email.ShouldBe("ana.perez@example.com");
        user.MerchantId.ShouldBe(merchantId);
        user.PasswordHash.ShouldBe(Hash);
        user.CreatedAt.ShouldBe(Now);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-at-sign")]
    [InlineData("@example.com")]
    [InlineData("ana@")]
    public void An_email_that_is_not_an_address_is_refused(string email)
    {
        Should.Throw<ArgumentException>(() => PanelUser.Create(Guid.CreateVersion7(), email, Hash, Now));
    }

    [Fact]
    public void An_email_longer_than_SMTP_allows_is_refused()
    {
        var email = new string('a', PanelUser.MaxEmailLength - "@example.com".Length + 1) + "@example.com";

        Should.Throw<ArgumentException>(() => PanelUser.Create(Guid.CreateVersion7(), email, Hash, Now));
    }

    [Fact]
    public void A_blank_or_oversized_hash_is_refused()
    {
        Should.Throw<ArgumentException>(() => PanelUser.Create(Guid.CreateVersion7(), "ana@example.com", " ", Now));
        Should.Throw<ArgumentException>(
            () => PanelUser.Create(Guid.CreateVersion7(), "ana@example.com", new string('h', PanelUser.MaxPasswordHashLength + 1), Now));
    }

    [Fact]
    public void A_stronger_hash_replaces_the_old_one()
    {
        var user = PanelUser.Create(Guid.CreateVersion7(), "ana@example.com", Hash, Now);

        user.UpgradePasswordHash("AQAAAAIAAYagAAAAEStrongerHashForTests");

        user.PasswordHash.ShouldBe("AQAAAAIAAYagAAAAEStrongerHashForTests");
        Should.Throw<ArgumentException>(() => user.UpgradePasswordHash(" "));
        user.PasswordHash.ShouldBe("AQAAAAIAAYagAAAAEStrongerHashForTests");
    }
}
