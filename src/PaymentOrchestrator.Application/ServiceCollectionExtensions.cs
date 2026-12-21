using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Application.Merchants;
using PaymentOrchestrator.Application.Metrics;
using PaymentOrchestrator.Application.Overview;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Application.Routing;
using PaymentOrchestrator.Application.Webhooks;

namespace PaymentOrchestrator.Application;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // The clock is a dependency, so tests can control time. Microseconds, as the databases keep them (D-045).
        services.TryAddSingleton<TimeProvider>(MicrosecondTimeProvider.Instance);
        services.AddScoped<MerchantService>();
        services.AddScoped<AccountService>();
        services.AddSingleton<ProcessorRouter>();
        services.AddSingleton<ProcessorCircuitBreaker>();
        services.AddScoped<PaymentService>();
        services.AddScoped<RoutingService>();
        services.AddSingleton<WebhookUrlPolicy>();
        services.AddScoped<WebhookEndpointService>();
        services.AddScoped<WebhookDeliveryService>();
        services.AddScoped<ReconciliationService>();
        services.AddScoped<DiscrepancyService>();
        services.AddScoped<ProcessorMetricsService>();
        services.AddScoped<MerchantOverviewService>();

        return services;
    }
}
