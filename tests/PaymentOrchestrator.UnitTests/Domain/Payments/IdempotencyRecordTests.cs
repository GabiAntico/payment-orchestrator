using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Domain.Payments;

public class IdempotencyRecordTests
{
    private const string RequestHash = "a1b2";
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static IdempotencyRecord Start(string key = "order-1001") =>
        IdempotencyRecord.Start(Guid.CreateVersion7(), key, RequestHash, Guid.CreateVersion7(), Now);

    [Fact]
    public void A_new_key_is_in_use_until_its_request_completes()
    {
        var record = Start();

        record.Check(RequestHash, Now.AddSeconds(30)).ShouldBe(IdempotencyCheck.InProgress);
        record.CompletedAt.ShouldBeNull();
    }

    [Fact]
    public void Once_completed_the_same_request_is_replayed_however_old()
    {
        var record = Start();

        record.Complete(Now.AddSeconds(1));

        record.Check(RequestHash, Now.AddSeconds(2)).ShouldBe(IdempotencyCheck.Replay);
        record.Check(RequestHash, Now.AddDays(30)).ShouldBe(IdempotencyCheck.Replay);
        record.CompletedAt.ShouldBe(Now.AddSeconds(1));
    }

    [Fact]
    public void A_request_unfinished_for_too_long_is_abandoned()
    {
        var record = Start();

        record.Check(RequestHash, Now + IdempotencyRecord.AbandonedAfter - TimeSpan.FromTicks(1)).ShouldBe(IdempotencyCheck.InProgress);
        record.Check(RequestHash, Now + IdempotencyRecord.AbandonedAfter).ShouldBe(IdempotencyCheck.Abandoned);
    }

    [Fact]
    public void A_different_request_with_the_same_key_is_rejected_in_every_state()
    {
        var record = Start();
        record.Check("c3d4", Now).ShouldBe(IdempotencyCheck.DifferentRequest);
        record.Check("c3d4", Now.AddDays(1)).ShouldBe(IdempotencyCheck.DifferentRequest);

        record.Complete(Now);

        record.Check("c3d4", Now).ShouldBe(IdempotencyCheck.DifferentRequest);
        record.Check(RequestHash.ToUpperInvariant(), Now).ShouldBe(IdempotencyCheck.DifferentRequest);
    }

    [Fact]
    public void A_refund_key_is_completed_from_the_start_and_points_to_its_refund()
    {
        var refundId = Guid.CreateVersion7();

        var record = IdempotencyRecord.ForRefund(Guid.CreateVersion7(), "refund-1", RequestHash, Guid.CreateVersion7(), refundId, Now);

        record.RefundId.ShouldBe(refundId);
        record.CompletedAt.ShouldBe(Now);
        record.Check(RequestHash, Now).ShouldBe(IdempotencyCheck.Replay);
        Should.Throw<ArgumentException>(
            () => IdempotencyRecord.ForRefund(Guid.CreateVersion7(), "refund-2", RequestHash, Guid.CreateVersion7(), Guid.Empty, Now));
    }

    [Fact]
    public void A_key_completes_only_once()
    {
        var record = Start();
        record.Complete(Now);

        Should.Throw<InvalidOperationException>(() => record.Complete(Now));
    }

    [Theory]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("order-1001")]
    [InlineData("Order_1001.retry~2")]
    public void Keys_of_visible_ascii_characters_are_valid(string key)
    {
        IdempotencyRecord.IsValidKey(key).ShouldBeTrue();
        Start(key).Key.ShouldBe(key);
    }

    // Non-ASCII keys could collide once stored as ASCII; spaces are easy to lose on the way.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("order 1001")]
    [InlineData("pedido-\u00f1")]
    [InlineData("order-1001\t")]
    public void Blank_non_ascii_or_spaced_keys_are_invalid(string? key)
    {
        IdempotencyRecord.IsValidKey(key).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => Start(key!));
    }

    [Fact]
    public void A_key_cannot_be_longer_than_255_characters()
    {
        Start(new string('k', IdempotencyRecord.MaxKeyLength)).Key.Length.ShouldBe(255);
        Should.Throw<ArgumentException>(() => Start(new string('k', IdempotencyRecord.MaxKeyLength + 1)));
    }

    [Fact]
    public void A_key_belongs_to_a_merchant_and_a_payment()
    {
        Should.Throw<ArgumentException>(() => IdempotencyRecord.Start(Guid.Empty, "order-1001", RequestHash, Guid.CreateVersion7(), Now));
        Should.Throw<ArgumentException>(() => IdempotencyRecord.Start(Guid.CreateVersion7(), "order-1001", RequestHash, Guid.Empty, Now));
    }
}
