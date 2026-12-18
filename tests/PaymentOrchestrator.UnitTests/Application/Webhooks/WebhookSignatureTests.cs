using PaymentOrchestrator.Application.Webhooks;
using PaymentOrchestrator.Domain.Webhooks;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Application.Webhooks;

public class WebhookSignatureTests
{
    // The example the Standard Webhooks specification publishes, so a receiver using any of its libraries
    // accepts our signatures. The prefix is joined here so the test value does not read as a real secret.
    private const string SpecSecretKey = "MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";

    [Fact]
    public void Signs_as_the_standard_webhooks_specification_does()
    {
        var signature = WebhookSignature.Sign(
            WebhookEndpoint.SecretPrefix + SpecSecretKey, "msg_p5jXN8AQM9LWM0D4loKWxJek", 1614265330, """{"test": 2432232314}""");

        signature.ShouldBe("v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=");
    }

    [Fact]
    public void Any_change_to_the_message_changes_the_signature()
    {
        var secret = WebhookEndpoint.SecretPrefix + SpecSecretKey;
        var signature = WebhookSignature.Sign(secret, "id", 1, "{}");

        WebhookSignature.Sign(secret, "other", 1, "{}").ShouldNotBe(signature);
        WebhookSignature.Sign(secret, "id", 2, "{}").ShouldNotBe(signature);
        WebhookSignature.Sign(secret, "id", 1, "{ }").ShouldNotBe(signature);
    }

    [Fact]
    public void A_secret_without_its_prefix_is_refused() =>
        Should.Throw<ArgumentException>(() => WebhookSignature.Sign(SpecSecretKey, "id", 1, "{}"));
}
