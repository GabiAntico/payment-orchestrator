using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PaymentOrchestrator.Api.Jobs;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Api;

public class AuthorizationExpiryRegistrationTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void The_job_is_scheduled_only_when_enabled(string? enabled, bool scheduled)
    {
        var services = Register(new() { ["AuthorizationExpiry:Enabled"] = enabled });

        services.Any(service => service.ServiceType == typeof(IHostedService)).ShouldBe(scheduled);
        services.ShouldContain(service => service.ServiceType == typeof(AuthorizationExpiryJob));
    }

    [Theory]
    [InlineData("Interval", "00:00:00")]
    [InlineData("BatchSize", "0")]
    [InlineData("BatchSize", "1001")]
    public void Invalid_settings_are_rejected(string setting, string value)
    {
        using var provider = Register(new() { [$"AuthorizationExpiry:{setting}"] = value }).BuildServiceProvider();

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<AuthorizationExpiryOptions>>().Value);
    }

    private static ServiceCollection Register(Dictionary<string, string?> settings)
    {
        var services = new ServiceCollection();
        services.AddAuthorizationExpiryJob(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        return services;
    }
}
