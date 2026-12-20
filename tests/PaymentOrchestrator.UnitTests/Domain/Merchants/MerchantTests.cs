using PaymentOrchestrator.Domain.Merchants;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Domain.Merchants;

public class MerchantTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Register_trims_the_name_and_issues_an_api_key()
    {
        var (merchant, apiKey) = Merchant.Register("  Acme Store  ", Now);

        merchant.Name.ShouldBe("Acme Store");
        merchant.CreatedAt.ShouldBe(Now);
        merchant.Id.Version.ShouldBe(7);
        ApiKey.IsWellFormed(apiKey).ShouldBeTrue();
    }

    [Fact]
    public void Register_keeps_only_the_hash_and_a_hint_of_the_key()
    {
        var (merchant, apiKey) = Merchant.Register("Acme Store", Now);

        merchant.ApiKeyHash.ShouldBe(ApiKey.Hash(apiKey));
        merchant.ApiKeyHint.ShouldBe(apiKey[..ApiKey.HintLength]);
        merchant.ApiKeyHash.ShouldNotContain(apiKey[ApiKey.Prefix.Length..]);
    }

    [Fact]
    public void Each_merchant_gets_its_own_id_and_key()
    {
        var first = Merchant.Register("Acme Store", Now);
        var second = Merchant.Register("Acme Store", Now);

        second.Merchant.Id.ShouldNotBe(first.Merchant.Id);
        second.ApiKey.ShouldNotBe(first.ApiKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Register_rejects_a_blank_name(string name) =>
        Should.Throw<ArgumentException>(() => Merchant.Register(name, Now));

    [Fact]
    public void Register_rejects_a_name_longer_than_the_maximum() =>
        Should.Throw<ArgumentException>(() => Merchant.Register(new string('a', Merchant.MaxNameLength + 1), Now));
}
