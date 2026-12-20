using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Routing;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Domain.Routing;

public class RoutingRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(Currency.USD, 1000, true)]
    [InlineData(Currency.USD, 5000, true)]
    [InlineData(Currency.USD, 999, false)]
    [InlineData(Currency.USD, 5001, false)]
    [InlineData(Currency.ARS, 2000, false)]
    public void A_rule_matches_payments_in_its_currency_and_inclusive_range(Currency currency, long amount, bool matches) =>
        RoutingRule.Create(Currency.USD, 1000, 5000, ["bravo"]).Matches(new Money(amount, currency)).ShouldBe(matches);

    [Theory]
    [InlineData(Currency.ARS)]
    [InlineData(Currency.USD)]
    public void A_rule_without_conditions_matches_every_payment(Currency currency) =>
        RoutingRule.Create(null, null, null, ["alpha"]).Matches(new Money(1, currency)).ShouldBeTrue();

    [Fact]
    public void A_bound_left_out_is_open() =>
        RoutingRule.Create(Currency.USD, 50_000, null, ["bravo"]).Matches(new Money(long.MaxValue, Currency.USD)).ShouldBeTrue();

    [Fact]
    public void A_rule_keeps_its_processors_in_order() =>
        RoutingRule.Create(Currency.USD, null, null, ["charlie", "bravo", "alpha"]).Processors.ShouldBe(["charlie", "bravo", "alpha"]);

    [Theory]
    [MemberData(nameof(InvalidRules))]
    public void Invalid_rules_are_rejected(Currency? currency, long? min, long? max, string[] processors, string code) =>
        Should.Throw<DomainException>(() => RoutingRule.Create(currency, min, max, processors)).Code.ShouldBe(code);

    public static TheoryData<Currency?, long?, long?, string[], string> InvalidRules => new()
    {
        { Currency.USD, null, null, [], DomainErrorCodes.InvalidRoutingProcessors },
        { Currency.USD, null, null, ["a", "b", "c", "d", "e", "f"], DomainErrorCodes.InvalidRoutingProcessors },
        { Currency.USD, null, null, ["alpha", " "], DomainErrorCodes.InvalidRoutingProcessors },
        { Currency.USD, null, null, ["alpha", "alpha"], DomainErrorCodes.InvalidRoutingProcessors },
        { null, 1000, null, ["alpha"], DomainErrorCodes.AmountRangeNeedsCurrency },
        { null, null, 1000, ["alpha"], DomainErrorCodes.AmountRangeNeedsCurrency },
        { Currency.USD, 2000, 1000, ["alpha"], DomainErrorCodes.InvalidAmountRange },
        { Currency.USD, -1, null, ["alpha"], DomainErrorCodes.InvalidAmountRange },
    };

    [Fact]
    public void The_first_matching_rule_wins()
    {
        var bigUsd = RoutingRule.Create(Currency.USD, 50_000, null, ["bravo"]);
        var anyUsd = RoutingRule.Create(Currency.USD, null, null, ["charlie"]);
        var routing = MerchantRouting.Create(Guid.CreateVersion7(), [bigUsd, anyUsd], Now);

        routing.Match(new Money(100_000, Currency.USD)).ShouldBe(bigUsd);
        routing.Match(new Money(1000, Currency.USD)).ShouldBe(anyUsd);
        routing.Match(new Money(1000, Currency.ARS)).ShouldBeNull();
    }

    [Fact]
    public void Rules_are_replaced_as_a_whole()
    {
        var routing = MerchantRouting.Create(Guid.CreateVersion7(), [RoutingRule.Create(null, null, null, ["alpha"])], Now);

        routing.Replace([], Now.AddHours(1));

        routing.Rules.ShouldBeEmpty();
        routing.UpdatedAt.ShouldBe(Now.AddHours(1));
        routing.Match(new Money(1000, Currency.USD)).ShouldBeNull();
    }

    [Fact]
    public void A_merchant_can_have_at_most_20_rules()
    {
        var rules = Enumerable.Range(0, MerchantRouting.MaxRules + 1).Select(_ => RoutingRule.Create(null, null, null, ["alpha"])).ToList();

        Should.Throw<DomainException>(() => MerchantRouting.Create(Guid.CreateVersion7(), rules, Now))
            .Code.ShouldBe(DomainErrorCodes.TooManyRoutingRules);
        MerchantRouting.Create(Guid.CreateVersion7(), rules[..MerchantRouting.MaxRules], Now).Rules.Count.ShouldBe(MerchantRouting.MaxRules);
    }
}
