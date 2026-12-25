using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Infrastructure;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Infrastructure.MercadoPago;

public class MercadoPagoRegistrationTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData("test-access-token", true)]
    public void It_is_there_only_with_its_credentials(string? accessToken, bool registered)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DependencyInjection.ProviderKey] = "Postgres",
                [$"ConnectionStrings:{DependencyInjection.ConnectionStringName}"] = "Server=unused",
                [DependencyInjection.MercadoPagoAccessTokenKey] = accessToken,
            })
            .Build();
        using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddInfrastructure(configuration)
            .BuildServiceProvider();

        var names = new ProcessorRouter(services.GetServices<IPaymentProcessor>()).Profiles.Select(profile => profile.Name);

        names.ShouldBe(registered ? ["alpha", "bravo", "charlie", "mercadopago"] : ["alpha", "bravo", "charlie"]);
    }
}
