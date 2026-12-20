using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PaymentOrchestrator.Api.Jobs;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Api;

public class UnknownPaymentResolutionRegistrationTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void The_job_is_scheduled_only_when_enabled(string? enabled, bool scheduled)
    {
        var services = Register(new() { ["UnknownPaymentResolution:Enabled"] = enabled });

        services.Any(service => service.ServiceType == typeof(IHostedService)).ShouldBe(scheduled);
        services.ShouldContain(service => service.ServiceType == typeof(UnknownPaymentResolutionJob));
    }

    [Theory]
    [InlineData("Interval", "00:00:00")]
    [InlineData("BatchSize", "0")]
    [InlineData("BatchSize", "1001")]
    public void Invalid_settings_are_rejected(string setting, string value)
    {
        using var provider = Register(new() { [$"UnknownPaymentResolution:{setting}"] = value }).BuildServiceProvider();

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<UnknownPaymentResolutionOptions>>().Value);
    }

    private static ServiceCollection Register(Dictionary<string, string?> settings)
    {
        var services = new ServiceCollection();
        services.AddUnknownPaymentResolutionJob(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        return services;
    }
}
