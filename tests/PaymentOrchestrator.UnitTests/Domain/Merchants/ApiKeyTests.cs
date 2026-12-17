using PaymentOrchestrator.Domain.Merchants;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Domain.Merchants;

public class ApiKeyTests
{
    [Fact]
    public void Generated_keys_are_well_formed_and_unique()
    {
        var keys = Enumerable.Range(0, 100).Select(_ => ApiKey.Generate()).ToList();

        keys.ShouldAllBe(key => ApiKey.IsWellFormed(key) && key.StartsWith(ApiKey.Prefix));
        keys.Distinct().Count().ShouldBe(keys.Count);
    }

    [Fact]
    public void Hash_is_deterministic_hexadecimal_and_differs_from_the_key()
    {
        var key = ApiKey.Generate();

        var hash = ApiKey.Hash(key);

        hash.ShouldBe(ApiKey.Hash(key));
        hash.ShouldMatch($"^[0-9A-F]{{{ApiKey.HashLength}}}$");
        hash.ShouldNotBe(ApiKey.Hash(ApiKey.Generate()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("po_test_short")]
    [InlineData("xx_test_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // right length, wrong prefix
    public void Rejects_values_that_cannot_be_keys(string? value) =>
        ApiKey.IsWellFormed(value).ShouldBeFalse();
}
