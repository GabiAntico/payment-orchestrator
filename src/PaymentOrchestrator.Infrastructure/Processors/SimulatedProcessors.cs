using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Infrastructure.Processors;

/// <summary>The simulated processors and their fees (docs/PRODUCT.md, "Simulated processors").</summary>
internal static class SimulatedProcessors
{
    /// <summary>The cheapest; in the demo, the unreliable one.</summary>
    public static readonly ProcessorProfile Alpha = new(
        "alpha", new HashSet<Currency> { Currency.ARS, Currency.USD }, FeeBasisPoints: 190, NoFixedFees);

    /// <summary>The most expensive, with a fixed fee per payment: the reliable one.</summary>
    public static readonly ProcessorProfile Bravo = new(
        "bravo",
        new HashSet<Currency> { Currency.ARS, Currency.USD },
        FeeBasisPoints: 290,
        new Dictionary<Currency, long> { [Currency.ARS] = 25_000, [Currency.USD] = 30 });

    /// <summary>Mid price, only for USD.</summary>
    public static readonly ProcessorProfile Charlie = new(
        "charlie", new HashSet<Currency> { Currency.USD }, FeeBasisPoints: 240, NoFixedFees);

    public static IReadOnlyList<ProcessorProfile> All => [Alpha, Bravo, Charlie];

    private static IReadOnlyDictionary<Currency, long> NoFixedFees => new Dictionary<Currency, long>();
}
