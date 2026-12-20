using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PaymentOrchestrator.Api.Authentication;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Api;

// The same validation runs at startup (ValidateOnStart) and on the first read of the options, as here.
public class PanelTokenRegistrationTests
{
    // 32 bytes, not random: a test value, which must not look like a real secret.
    private static readonly byte[] KeyBytes = Enumerable.Range(1, PanelTokenOptions.MinSigningKeyBytes).Select(value => (byte)value).ToArray();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA==")] // 16 bytes: too short for HMAC-SHA256.
    [InlineData("not base64 at all")]
    public void Outside_development_a_missing_short_or_invalid_key_stops_the_start(string? key)
    {
        using var provider = Register(Environments.Production, key);

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<PanelTokenOptions>>().Value);
    }

    [Fact]
    public void Outside_development_the_configured_key_signs_the_tokens()
    {
        using var provider = Register(Environments.Production, Convert.ToBase64String(KeyBytes));

        _ = provider.GetRequiredService<IOptions<PanelTokenOptions>>().Value;
        provider.GetRequiredService<PanelSigningKey>().Key.Key.ShouldBe(KeyBytes);
    }

    [Fact]
    public void In_development_a_missing_key_is_made_at_startup_and_differs_each_time()
    {
        using var first = Register(Environments.Development, key: null);
        using var second = Register(Environments.Development, key: null);

        _ = first.GetRequiredService<IOptions<PanelTokenOptions>>().Value;
        var made = first.GetRequiredService<PanelSigningKey>().Key.Key;
        made.Length.ShouldBe(PanelTokenOptions.MinSigningKeyBytes);
        second.GetRequiredService<PanelSigningKey>().Key.Key.ShouldNotBe(made);
    }

    [Theory]
    [InlineData("")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA==")]
    public void In_development_a_configured_key_must_still_be_valid(string key)
    {
        using var provider = Register(Environments.Development, key);

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<PanelTokenOptions>>().Value);
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("1.00:00:01")]
    public void A_lifetime_that_is_not_positive_or_is_longer_than_a_day_stops_the_start(string lifetime)
    {
        using var provider = Register(Environments.Production, Convert.ToBase64String(KeyBytes), lifetime);

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<PanelTokenOptions>>().Value);
    }

    private static ServiceProvider Register(string environment, string? key, string? lifetime = null)
    {
        var settings = new Dictionary<string, string?> { ["PanelTokens:SigningKey"] = key };
        if (lifetime is not null)
        {
            settings["PanelTokens:Lifetime"] = lifetime;
        }

        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment(environment));
        services.AddAuthentication().AddPanelTokens(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        return services.BuildServiceProvider();
    }

    private sealed class TestEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;

        public string ApplicationName { get; set; } = "PaymentOrchestrator.Api";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
