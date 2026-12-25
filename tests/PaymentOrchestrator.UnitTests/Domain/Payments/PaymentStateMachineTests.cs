using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Domain.Payments;

/// <summary>
/// Every action from every status: allowed ones succeed, the rest fail and change nothing.
/// The expected table is written out here, independently of the one in <see cref="Payment"/>.
/// </summary>
public class PaymentStateMachineTests
{
    private static readonly DateTimeOffset Created = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static readonly Dictionary<string, Action<Payment>> Actions = new()
    {
        ["Authorize"] = payment => payment.Authorize(Created.AddMinutes(1)),
        ["Decline"] = payment => payment.Decline("insufficient_funds", Created.AddMinutes(1)),
        ["Fail"] = payment => payment.Fail("no_processor_available", Created.AddMinutes(1)),
        ["MarkUnknown"] = payment => payment.MarkUnknown("processor_timeout", Created.AddMinutes(1)),
        ["Capture"] = payment => payment.Capture(Created.AddHours(1)),
        ["Void"] = payment => payment.Void(Created.AddHours(1)),
        ["Expire"] = payment => payment.Expire(Created.AddDays(8)),
        ["Refund"] = payment => payment.Refund(new Money(100, Currency.USD), Created.AddDays(1)),
    };

    private static readonly Dictionary<string, PaymentStatus[]> AllowedFrom = new()
    {
        ["Authorize"] = [PaymentStatus.Pending, PaymentStatus.Unknown],
        ["Decline"] = [PaymentStatus.Pending, PaymentStatus.Unknown],
        ["Fail"] = [PaymentStatus.Pending, PaymentStatus.Unknown],
        ["MarkUnknown"] = [PaymentStatus.Pending],
        ["Capture"] = [PaymentStatus.Authorized],
        ["Void"] = [PaymentStatus.Authorized],
        ["Expire"] = [PaymentStatus.Authorized],
        ["Refund"] = [PaymentStatus.Captured, PaymentStatus.PartiallyRefunded],
    };

    public static TheoryData<PaymentStatus, string> AllowedActions() => Cases(allowed: true);

    public static TheoryData<PaymentStatus, string> ForbiddenActions() => Cases(allowed: false);

    [Theory]
    [MemberData(nameof(AllowedActions))]
    public void Allowed_actions_succeed(PaymentStatus status, string action)
    {
        var payment = PaymentIn(status);

        Should.NotThrow(() => Actions[action](payment));
    }

    [Theory]
    [MemberData(nameof(ForbiddenActions))]
    public void Forbidden_actions_fail_and_change_nothing(PaymentStatus status, string action)
    {
        var payment = PaymentIn(status);
        var updatedAt = payment.UpdatedAt;
        var refunded = payment.RefundedAmount;

        var error = Should.Throw<InvalidPaymentTransitionException>(() => Actions[action](payment));

        error.Code.ShouldBe(DomainErrorCodes.InvalidPaymentTransition);
        error.From.ShouldBe(status);
        payment.Status.ShouldBe(status);
        payment.UpdatedAt.ShouldBe(updatedAt);
        payment.RefundedAmount.ShouldBe(refunded);
    }

    [Fact]
    public void Every_status_is_covered() =>
        Enum.GetValues<PaymentStatus>().ShouldAllBe(status => PaymentIn(status).Status == status);

    /// <summary>A USD 10.00 payment brought to <paramref name="status"/> through allowed actions.</summary>
    internal static Payment PaymentIn(PaymentStatus status)
    {
        var payment = Payment.Create(Guid.CreateVersion7(), new Money(1000, Currency.USD), "tok_approved", Created);
        switch (status)
        {
            case PaymentStatus.Pending:
                break;
            case PaymentStatus.Authorized:
                payment.Authorize(Created);
                break;
            case PaymentStatus.Declined:
                payment.Decline("insufficient_funds", Created);
                break;
            case PaymentStatus.Failed:
                payment.Fail("no_processor_available", Created);
                break;
            case PaymentStatus.Unknown:
                payment.MarkUnknown("processor_timeout", Created);
                break;
            case PaymentStatus.Captured:
                payment.Authorize(Created);
                payment.Capture(Created);
                break;
            case PaymentStatus.Voided:
                payment.Authorize(Created);
                payment.Void(Created);
                break;
            case PaymentStatus.Expired:
                payment.Authorize(Created);
                payment.Expire(Created + Payment.DefaultAuthorizationLifetime);
                break;
            case PaymentStatus.PartiallyRefunded:
                payment.Authorize(Created);
                payment.Capture(Created);
                payment.Refund(new Money(300, Currency.USD), Created);
                break;
            case PaymentStatus.Refunded:
                payment.Authorize(Created);
                payment.Capture(Created);
                payment.Refund(new Money(1000, Currency.USD), Created);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, "Add the new status here.");
        }

        return payment;
    }

    private static TheoryData<PaymentStatus, string> Cases(bool allowed)
    {
        var cases = new TheoryData<PaymentStatus, string>();
        foreach (var status in Enum.GetValues<PaymentStatus>())
        {
            foreach (var action in Actions.Keys.Where(action => AllowedFrom[action].Contains(status) == allowed))
            {
                cases.Add(status, action);
            }
        }

        return cases;
    }
}
