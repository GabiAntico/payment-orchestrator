using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Routing;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Application.Payments;

public class ProcessorRouterTests
{
    // The simulated processors' fees (docs/PRODUCT.md).
    private static readonly ProcessorProfile Alpha = Profile("alpha", 190, [Currency.ARS, Currency.USD]);
    private static readonly ProcessorProfile Bravo = Profile("bravo", 290, [Currency.ARS, Currency.USD], arsFixed: 25_000, usdFixed: 30);
    private static readonly ProcessorProfile Charlie = Profile("charlie", 240, [Currency.USD]);

    [Theory]
    [InlineData(1050, 20)] // 19.95 cents, rounded half away from zero.
    [InlineData(1000, 19)]
    [InlineData(1, 0)]
    public void The_percentage_fee_is_rounded_to_the_minor_unit(long amount, long fee) =>
        Alpha.Fee(new Money(amount, Currency.USD)).ShouldBe(new Money(fee, Currency.USD));

    [Fact]
    public void The_fixed_fee_of_the_currency_is_added()
    {
        Bravo.Fee(new Money(10_000, Currency.USD)).ShouldBe(new Money(290 + 30, Currency.USD));
        Bravo.Fee(new Money(10_000, Currency.ARS)).ShouldBe(new Money(290 + 25_000, Currency.ARS));
    }

    [Fact]
    public void The_fee_of_the_largest_amount_does_not_overflow()
    {
        // 9_223_372_036_854_775_807 * 1.9 % = 175_244_068_700_240_740.33; a long multiplication would wrap.
        Alpha.Fee(new Money(long.MaxValue, Currency.USD)).ShouldBe(new Money(175_244_068_700_240_740, Currency.USD));
        Bravo.Fee(new Money(long.MaxValue, Currency.USD)).Amount.ShouldBeGreaterThan(Alpha.Fee(new Money(long.MaxValue, Currency.USD)).Amount);
        Names(Router(Bravo, Alpha).Route(new Money(long.MaxValue, Currency.USD), "tok_approved")).ShouldBe(["alpha", "bravo"]);
    }

    [Fact]
    public void There_is_no_fee_for_a_currency_the_processor_does_not_accept() =>
        Should.Throw<ArgumentException>(() => Charlie.Fee(new Money(1000, Currency.ARS)));

    [Fact]
    public void A_route_has_the_processors_that_accept_the_currency_cheapest_first()
    {
        var router = Router(Bravo, Charlie, Alpha);

        Names(router.Route(new Money(10_000, Currency.USD), "tok_approved")).ShouldBe(["alpha", "charlie", "bravo"]);
        Names(router.Route(new Money(10_000, Currency.ARS), "tok_approved")).ShouldBe(["alpha", "bravo"]);
    }

    [Fact]
    public void The_order_depends_on_the_amount_when_a_processor_has_a_fixed_fee()
    {
        // 1 % + 0.30 against 3 %: the fixed fee weighs on small payments only.
        var router = Router(
            Profile("fixed", 100, [Currency.USD], usdFixed: 30), Profile("percent", 300, [Currency.USD]));

        Names(router.Route(new Money(1000, Currency.USD), "tok_approved")).ShouldBe(["percent", "fixed"]);
        Names(router.Route(new Money(100_000, Currency.USD), "tok_approved")).ShouldBe(["fixed", "percent"]);
    }

    [Fact]
    public void Equal_fees_are_ordered_by_name_so_routing_is_repeatable() =>
        Names(Router(Profile("b", 100, [Currency.USD]), Profile("a", 100, [Currency.USD])).Route(new Money(1000, Currency.USD), "tok_approved"))
            .ShouldBe(["a", "b"]);

    [Fact]
    public void A_matching_rule_sets_the_route_in_its_own_order_even_if_it_costs_more()
    {
        var rule = RoutingRule.Create(Currency.USD, null, null, ["bravo", "charlie"]);

        Names(Router(Alpha, Bravo, Charlie).Route(new Money(10_000, Currency.USD), "tok_approved", rule)).ShouldBe(["bravo", "charlie"]);
    }

    [Fact]
    public void Processors_of_a_rule_that_are_gone_or_do_not_accept_the_currency_are_skipped()
    {
        var rule = RoutingRule.Create(null, null, null, ["removed", "charlie", "bravo"]);

        Names(Router(Alpha, Bravo, Charlie).Route(new Money(10_000, Currency.ARS), "tok_approved", rule)).ShouldBe(["bravo"]);
    }

    [Fact]
    public void When_no_processor_of_the_rule_can_take_the_payment_the_default_route_is_used()
    {
        var rule = RoutingRule.Create(null, null, null, ["charlie"]);

        Names(Router(Alpha, Bravo, Charlie).Route(new Money(10_000, Currency.ARS), "tok_approved", rule)).ShouldBe(["alpha", "bravo"]);
    }

    [Fact]
    public void A_route_is_empty_when_no_processor_accepts_the_currency() =>
        Router(Charlie).Route(new Money(1000, Currency.ARS), "tok_approved").ShouldBeEmpty();

    [Fact]
    public void A_token_of_one_processor_goes_only_to_it_whatever_the_rules_say()
    {
        var rule = RoutingRule.Create(null, null, null, ["alpha"]);
        var router = Router(Alpha, Bravo, Own("own", "own"), Own("other", "other"));

        Names(router.Route(new Money(10_000, Currency.ARS), "own:visa:abc123")).ShouldBe(["own"]);
        Names(router.Route(new Money(10_000, Currency.ARS), "own:visa:abc123", rule)).ShouldBe(["own"]);
    }

    [Theory]
    [InlineData("own:visa:abc123", Currency.USD)] // Its processor does not accept the currency.
    [InlineData("gone:visa:abc123", Currency.ARS)] // Its processor is not configured.
    public void A_token_its_processor_cannot_take_goes_nowhere(string token, Currency currency) =>
        Router(Alpha, Bravo, Own("own", "own")).Route(new Money(10_000, currency), token).ShouldBeEmpty();

    [Theory]
    [InlineData("tok_approved")]
    [InlineData("own")]
    [InlineData("OWN:abc")]
    public void Any_other_token_never_reaches_a_processor_that_takes_only_its_own(string token)
    {
        var rule = RoutingRule.Create(null, null, null, ["own", "bravo"]);
        var router = Router(Alpha, Bravo, Own("own", "own"));

        Names(router.Route(new Money(10_000, Currency.ARS), token)).ShouldNotContain("own");
        Names(router.Route(new Money(10_000, Currency.ARS), token, rule)).ShouldNotContain("own");
    }

    [Fact]
    public void Only_a_processor_with_tokens_of_its_own_may_have_no_known_fee()
    {
        Should.Throw<ArgumentException>(() => Router(Alpha with { FeeBasisPoints = null }));
        Should.Throw<InvalidOperationException>(() => Own("own", "own").Fee(new Money(1000, Currency.ARS)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("o")]
    [InlineData("Own")]
    [InlineData("own:")]
    [InlineData("tok_own")]
    public void Token_prefixes_must_be_valid(string prefix) =>
        Should.Throw<ArgumentException>(() => Router(Own("own", prefix)));

    [Fact]
    public void Two_processors_cannot_share_a_token_prefix() =>
        Should.Throw<ArgumentException>(() => Router(Own("one", "own"), Own("two", "own")));

    [Fact]
    public void A_processor_is_found_by_its_exact_name()
    {
        var router = Router(Alpha, Bravo);

        router.Find("bravo")!.Profile.ShouldBe(Bravo);
        router.Find("Bravo").ShouldBeNull();
        router.Find("charlie").ShouldBeNull();
        router.Profiles.Select(profile => profile.Name).ShouldBe(["alpha", "bravo"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Alpha")]
    [InlineData("alpha processor")]
    [InlineData("a-processor-name-longer-than-20")]
    public void Processor_names_must_be_valid(string name) =>
        Should.Throw<ArgumentException>(() => Router(Profile(name, 100, [Currency.USD])));

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(10_001, 0)]
    [InlineData(100, -1)]
    public void Fees_must_be_between_0_and_100_percent_plus_a_fixed_fee_that_is_not_negative(int feeBasisPoints, long usdFixed) =>
        Should.Throw<ArgumentException>(() => Router(Profile("odd", feeBasisPoints, [Currency.USD], usdFixed: usdFixed)));

    [Fact]
    public void A_processor_must_hold_the_funds_of_an_authorization_for_some_time() =>
        Should.Throw<ArgumentException>(() => Router(Alpha with { AuthorizationLifetime = TimeSpan.Zero }));

    [Fact]
    public void Two_processors_cannot_share_a_name() =>
        Should.Throw<ArgumentException>(() => Router(Alpha, Profile("alpha", 100, [Currency.USD])));

    /// <summary>One that takes only the tokens its own card form makes, in ARS, for a fee nobody here knows.</summary>
    private static ProcessorProfile Own(string name, string prefix) =>
        new(name, new HashSet<Currency> { Currency.ARS }, FeeBasisPoints: null, new Dictionary<Currency, long>(), prefix);

    private static ProcessorProfile Profile(
        string name, int feeBasisPoints, Currency[] currencies, long arsFixed = 0, long usdFixed = 0) =>
        new(
            name,
            currencies.ToHashSet(),
            feeBasisPoints,
            new Dictionary<Currency, long> { [Currency.ARS] = arsFixed, [Currency.USD] = usdFixed });

    private static ProcessorRouter Router(params ProcessorProfile[] profiles) =>
        new(profiles.Select(profile => new StubProcessor(profile)));

    private static string[] Names(IReadOnlyList<IPaymentProcessor> route) => [.. route.Select(processor => processor.Profile.Name)];

    private sealed class StubProcessor(ProcessorProfile profile) : IPaymentProcessor
    {
        public ProcessorProfile Profile => profile;

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Pending));

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
