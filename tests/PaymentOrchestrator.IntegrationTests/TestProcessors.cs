using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.IntegrationTests;

/// <summary>Helpers for tests that replace the simulated processors with their own.</summary>
internal static class TestProcessors
{
    /// <summary>The simulated processor every USD and ARS payment goes to by default: the cheapest.</summary>
    public const string DefaultProcessor = "alpha";

    /// <summary>A processor accepting the given currencies (both when none is given), with a 1 % fee.</summary>
    public static ProcessorProfile Profile(string name, params Currency[] currencies) =>
        Profile(name, feeBasisPoints: 100, currencies);

    public static ProcessorProfile Profile(string name, int feeBasisPoints, params Currency[] currencies) =>
        new(
            name,
            (currencies.Length == 0 ? [Currency.ARS, Currency.USD] : currencies).ToHashSet(),
            feeBasisPoints,
            new Dictionary<Currency, long>());

    /// <summary>A processor that takes only the tokens of its own card form, <c>own:…</c>, in ARS (D-055).</summary>
    public static ProcessorProfile OwnTokensProfile(string name = "own-form") =>
        new(name, new HashSet<Currency> { Currency.ARS }, FeeBasisPoints: null, new Dictionary<Currency, long>(), TokenPrefix: "own");

    /// <summary>Removes every configured processor and adds these.</summary>
    public static IServiceCollection UseOnlyProcessors(this IServiceCollection services, params IPaymentProcessor[] processors)
    {
        services.RemoveAll<IPaymentProcessor>();
        foreach (var processor in processors)
        {
            services.AddSingleton(processor);
        }

        return services;
    }
}

/// <summary>A processor that approves and confirms everything.</summary>
internal sealed class ApprovingProcessor(ProcessorProfile profile) : IPaymentProcessor
{
    public ProcessorProfile Profile => profile;

    public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Approved));

    public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
        Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Approved));
}
