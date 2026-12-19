extern alias web;

using Shouldly;
using Processor = web::PaymentOrchestrator.Web.Api.Processor;
using RoutingForm = web::PaymentOrchestrator.Web.Routing.RoutingForm;
using RoutingRule = web::PaymentOrchestrator.Web.Api.RoutingRule;
using RuleInput = web::PaymentOrchestrator.Web.Routing.RuleInput;

namespace PaymentOrchestrator.UnitTests.Web;

// The routing editor's buttons and checks, without the page (D-041).
public class RoutingFormTests
{
    private static readonly Processor[] Processors =
    [
        new("alpha", ["ARS", "USD"], 190, [], "Closed"),
        new("charlie", ["USD"], 240, [], "Closed"),
    ];

    [Fact]
    public void Saved_rules_become_text_with_one_slot_per_processor()
    {
        var inputs = RoutingForm.From([new RoutingRule("USD", 50_000, null, ["charlie"])], slots: 2);

        var input = inputs.ShouldHaveSingleItem();
        input.Currency.ShouldBe("USD");
        input.MinAmount.ShouldBe("500.00");
        input.MaxAmount.ShouldBeNull();
        input.Processors.ShouldBe(["charlie", string.Empty]);
    }

    [Fact]
    public void Add_puts_an_empty_rule_last_up_to_the_api_limit()
    {
        var rules = Rules("a", "b");

        RoutingForm.TryApply("add", rules, slots: 3).ShouldBeTrue();

        rules.Count.ShouldBe(3);
        rules[2].Processors.ShouldBe([string.Empty, string.Empty, string.Empty]);

        var full = Rules([.. Enumerable.Range(0, RoutingForm.MaxRules).Select(i => $"r{i}")]);
        RoutingForm.TryApply("add", full, slots: 3).ShouldBeTrue();
        full.Count.ShouldBe(RoutingForm.MaxRules);
    }

    [Theory]
    [InlineData("up-1", "b,a,c")]
    [InlineData("down-1", "a,c,b")]
    [InlineData("remove-1", "a,c")]
    [InlineData("up-0", "a,b,c")]
    [InlineData("down-2", "a,b,c")]
    public void Up_down_and_remove_change_the_order(string action, string expected)
    {
        var rules = Rules("a", "b", "c");

        RoutingForm.TryApply(action, rules, slots: 1).ShouldBeTrue();

        string.Join(",", rules.Select(rule => rule.Currency)).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("save")]
    [InlineData("remove-3")]
    [InlineData("remove--1")]
    [InlineData("remove-")]
    [InlineData("swap-1")]
    public void Anything_else_is_the_save_button_and_changes_nothing(string? action)
    {
        var rules = Rules("a", "b", "c");

        RoutingForm.TryApply(action, rules, slots: 1).ShouldBeFalse();

        string.Join(",", rules.Select(rule => rule.Currency)).ShouldBe("a,b,c");
    }

    [Fact]
    public void A_valid_form_becomes_rules_in_minor_units_skipping_empty_slots()
    {
        RuleInput[] inputs =
        [
            new() { Currency = "USD", MinAmount = " 500 ", MaxAmount = "1000.50", Processors = [string.Empty, "charlie", "alpha"] },
            new() { Currency = string.Empty, Processors = ["alpha", null] },
        ];

        RoutingForm.TryBuild(inputs, Processors, out var rules, out var errors).ShouldBeTrue();

        errors.ShouldBeEmpty();
        rules.Select(rule => $"{rule.Currency}|{rule.MinAmount}|{rule.MaxAmount}|{string.Join(",", rule.Processors)}")
            .ShouldBe(["USD|50000|100050|charlie,alpha", "|||alpha"]);
    }

    [Fact]
    public void Every_rule_to_fix_is_named_and_nothing_is_built()
    {
        RuleInput[] inputs =
        [
            new() { Currency = "USD", Processors = ["alpha"] },
            new() { Currency = "EUR", MinAmount = "0", Processors = ["alpha", "alpha", "zeta"] },
        ];

        RoutingForm.TryBuild(inputs, Processors, out var rules, out var errors).ShouldBeFalse();

        rules.ShouldBeEmpty();
        errors.ShouldBe(
        [
            "Rule 2: no processor accepts EUR; the minimum must be an amount such as 500.00, more than zero, or empty; "
            + "alpha is chosen twice; alpha does not accept EUR; there is no processor named zeta.",
        ]);
    }

    [Fact]
    public void More_rules_than_the_api_takes_are_refused()
    {
        var inputs = Enumerable.Range(0, RoutingForm.MaxRules + 1).Select(_ => new RuleInput { Processors = ["alpha"] }).ToList();

        RoutingForm.TryBuild(inputs, Processors, out _, out var errors).ShouldBeFalse();

        errors.ShouldBe(["At most 20 rules."]);
    }

    private static List<RuleInput> Rules(params string[] names) =>
        [.. names.Select(name => new RuleInput { Currency = name, Processors = [string.Empty] })];
}
