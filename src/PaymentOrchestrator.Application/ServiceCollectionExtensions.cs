using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PaymentOrchestrator.Application.Merchants;
using PaymentOrchestrator.Application.Payments;

namespace PaymentOrchestrator.Application;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // The clock is a dependency, so tests can control time.
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<MerchantService>();
        services.AddSingleton<ProcessorRouter>();
        services.AddScoped<PaymentService>();

        return services;
    }
}
