using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Domain.Payments;

/// <summary>Part or all of a captured payment returned to the customer.</summary>
public sealed class PaymentRefund
{
    // For EF Core, which creates the object and then sets its properties.
    private PaymentRefund()
    {
    }

    internal PaymentRefund(Guid id, Money amount, DateTimeOffset createdAt)
    {
        Id = id;
        Amount = amount;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Money Amount { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
