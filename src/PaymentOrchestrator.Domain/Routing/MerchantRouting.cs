using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Domain.Routing;

/// <summary>
/// A merchant's routing rules, evaluated in order: the first one that matches a payment chooses its
/// processors. Replaced as a whole, so it is never half edited (D-024).
/// </summary>
public sealed class MerchantRouting
{
    public const int MaxRules = 20;

    private List<RoutingRule> rules = [];

    // For EF Core, which creates the object and then sets its properties.
    private MerchantRouting()
    {
    }

    public Guid MerchantId { get; private set; }

    public IReadOnlyList<RoutingRule> Rules => rules;

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// 0 when the rules are first saved, then one more on every save. The database layer keeps it (it is the
    /// row's concurrency token); clients see it as the rules' revision (D-041).
    /// </summary>
    public int Version { get; private set; }

    /// <summary>The rules' revision: 0 before the merchant saves any, then 1, 2, … one per save (D-041).</summary>
    public static int RevisionOf(MerchantRouting? routing) => routing is null ? 0 : routing.Version + 1;

    /// <exception cref="DomainException">More than <see cref="MaxRules"/> rules.</exception>
    public static MerchantRouting Create(Guid merchantId, IReadOnlyList<RoutingRule> rules, DateTimeOffset now)
    {
        if (merchantId == Guid.Empty)
        {
            throw new ArgumentException("Routing rules belong to a merchant.", nameof(merchantId));
        }

        var routing = new MerchantRouting { MerchantId = merchantId };
        routing.Replace(rules, now);
        return routing;
    }

    /// <summary>Replaces every rule. An empty list leaves every payment to the default route.</summary>
    /// <exception cref="DomainException">More than <see cref="MaxRules"/> rules.</exception>
    public void Replace(IReadOnlyList<RoutingRule> newRules, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(newRules);
        if (newRules.Count > MaxRules)
        {
            throw new DomainException(DomainErrorCodes.TooManyRoutingRules, $"A merchant can have at most {MaxRules} routing rules.");
        }

        rules = [.. newRules];
        UpdatedAt = now;
    }

    /// <summary>The first rule that matches the payment, or null for the default route.</summary>
    public RoutingRule? Match(Money amount) => rules.FirstOrDefault(rule => rule.Matches(amount));
}
