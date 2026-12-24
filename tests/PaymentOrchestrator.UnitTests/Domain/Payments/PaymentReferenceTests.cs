using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Domain.Payments;

public class PaymentReferenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid MerchantId = Guid.CreateVersion7();
    private static readonly Money Amount = new(1000, Currency.USD);

    [Fact]
    public void A_payment_keeps_its_reference_and_every_event_names_it()
    {
        var payment = Payment.Create(MerchantId, Amount, "tok_approved", Now, "order-42");
        payment.StartAttempt("alpha", Now);
        payment.Authorize(Now.AddSeconds(1));

        payment.Reference.ShouldBe("order-42");
        payment.NewEvents.ShouldHaveSingleItem().Reference.ShouldBe("order-42");
    }

    [Fact]
    public void A_reference_is_optional()
    {
        var payment = Payment.Create(MerchantId, Amount, "tok_approved", Now);
        payment.StartAttempt("alpha", Now);
        payment.Authorize(Now.AddSeconds(1));

        payment.Reference.ShouldBeNull();
        payment.NewEvents.ShouldHaveSingleItem().Reference.ShouldBeNull();
    }

    [Theory]
    [InlineData("order-42")]
    [InlineData("PCPS-000123")]
    [InlineData("a")]
    [InlineData("ord_01JF#2024/12:a.b~!")]
    public void A_reference_is_1_to_64_visible_ascii_characters(string reference)
    {
        Payment.IsValidReference(reference).ShouldBeTrue();
        Payment.IsValidReference(new string('x', Payment.MaxReferenceLength)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("order 42")]
    [InlineData("order-42 ")]
    [InlineData("pedido-ñ")]
    [InlineData("order\t42")]
    [InlineData("order\u007f")]
    public void A_reference_has_no_spaces_control_or_non_ascii_characters(string reference)
    {
        Payment.IsValidReference(reference).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => Payment.Create(MerchantId, Amount, "tok_approved", Now, reference));
    }

    [Fact]
    public void A_reference_has_at_most_64_characters()
    {
        var reference = new string('x', Payment.MaxReferenceLength + 1);

        Payment.IsValidReference(reference).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => Payment.Create(MerchantId, Amount, "tok_approved", Now, reference));
    }
}
