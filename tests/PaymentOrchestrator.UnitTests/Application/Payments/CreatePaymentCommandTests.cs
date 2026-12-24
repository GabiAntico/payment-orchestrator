using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Application.Payments;

public class CreatePaymentCommandTests
{
    private static readonly Money Amount = new(1050, Currency.USD);

    [Fact]
    public void Without_a_reference_the_fingerprint_is_the_one_of_earlier_versions()
    {
        // SHA-256 of "1050|840|tok_approved", the form of 1.2.0 and earlier: a key saved before the reference
        // existed still matches its retries.
        new CreatePaymentCommand(Amount, "tok_approved").Fingerprint()
            .ShouldBe("969b0b406c6cff1026c35aeccfaeadbf7879550a72f32e5b2464e16acc39caa9");
    }

    [Fact]
    public void The_reference_is_part_of_the_fingerprint()
    {
        var withoutReference = new CreatePaymentCommand(Amount, "tok_approved").Fingerprint();
        var withReference = new CreatePaymentCommand(Amount, "tok_approved", "order-42").Fingerprint();

        withReference.ShouldNotBe(withoutReference);
        new CreatePaymentCommand(Amount, "tok_approved", "order-42").Fingerprint().ShouldBe(withReference);
        new CreatePaymentCommand(Amount, "tok_approved", "order-43").Fingerprint().ShouldNotBe(withReference);
    }

    [Fact]
    public void No_two_requests_share_a_fingerprint_whatever_their_text_holds()
    {
        string[] fingerprints =
        [
            new CreatePaymentCommand(Amount, "tok_ab", "c").Fingerprint(),
            new CreatePaymentCommand(Amount, "tok_a", "bc").Fingerprint(),
            new CreatePaymentCommand(Amount, "tok_a|2:bc").Fingerprint(),
            new CreatePaymentCommand(Amount, "tok_a|2:bc", "x").Fingerprint(),
            new CreatePaymentCommand(Amount, "tok_a", "bc|1:x").Fingerprint(),
        ];

        fingerprints.Distinct().Count().ShouldBe(fingerprints.Length);
    }
}
