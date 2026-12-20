using FluentValidation;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Routing;

namespace PaymentOrchestrator.Api.Routing;

/// <param name="Currency">Only payments in this currency; leave it out for any currency.</param>
/// <param name="MinAmount">Only payments of at least this amount, in minor units (inclusive). Needs a currency.</param>
/// <param name="MaxAmount">Only payments of at most this amount, in minor units (inclusive). Needs a currency.</param>
/// <param name="Processors">The processors to try, in order, by name (see <c>GET /api/v1/processors</c>).</param>
public sealed record RoutingRuleDto(Currency? Currency, long? MinAmount, long? MaxAmount, IReadOnlyList<string> Processors)
{
    public static RoutingRuleDto From(RoutingRule rule) => new(rule.Currency, rule.MinAmount, rule.MaxAmount, rule.Processors);

    public RoutingRule ToRule() => RoutingRule.Create(Currency, MinAmount, MaxAmount, Processors);
}

/// <param name="Rules">Evaluated in order: the first that matches a payment chooses its processors. Empty for the default route.</param>
public sealed record ReplaceRoutingRulesRequest(IReadOnlyList<RoutingRuleDto> Rules);

public sealed class ReplaceRoutingRulesRequestValidator : AbstractValidator<ReplaceRoutingRulesRequest>
{
    public ReplaceRoutingRulesRequestValidator()
    {
        RuleFor(request => request.Rules).NotNull().Must(rules => rules.Count <= MerchantRouting.MaxRules)
            .WithMessage($"At most {MerchantRouting.MaxRules} rules.");
        RuleForEach(request => request.Rules).NotNull().ChildRules(rule =>
        {
            rule.RuleFor(dto => dto.Currency).IsInEnum();
            rule.RuleFor(dto => dto.Processors).NotEmpty().Must(processors => processors.Count <= RoutingRule.MaxProcessors)
                .WithMessage($"1 to {RoutingRule.MaxProcessors} processors.");
            rule.RuleForEach(dto => dto.Processors).NotEmpty().MaximumLength(Payment.MaxProcessorLength);
        });
    }
}

/// <param name="UpdatedAt">When the rules were last replaced; null if the merchant never set any.</param>
public sealed record RoutingRulesResponse(IReadOnlyList<RoutingRuleDto> Rules, DateTimeOffset? UpdatedAt)
{
    public static RoutingRulesResponse From(MerchantRouting? routing) =>
        routing is null ? new([], null) : new([.. routing.Rules.Select(RoutingRuleDto.From)], routing.UpdatedAt);
}
