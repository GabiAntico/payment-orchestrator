namespace PaymentOrchestrator.Domain.Payments;

/// <summary>
/// One call to a processor to authorize a payment. Saved before the call, so a crash in the middle
/// still leaves a record of which processor was asked, and with which id (D-025).
/// </summary>
public sealed class PaymentAttempt
{
    // For EF Core, which creates the object and then sets its properties.
    private PaymentAttempt() => Processor = string.Empty;

    internal PaymentAttempt(Guid id, int number, string processor, DateTimeOffset startedAt)
    {
        Id = id;
        Number = number;
        Processor = processor;
        StartedAt = startedAt;
    }

    /// <summary>
    /// Sent to the processor as the authorization's idempotency key: the processor knows the
    /// authorization by this id, and a repeated request with it never charges twice.
    /// </summary>
    public Guid Id { get; private set; }

    /// <summary>1 for the first attempt of the payment, 2 for the first failover, and so on.</summary>
    public int Number { get; private set; }

    public string Processor { get; private set; }

    /// <summary>What the processor answered; null while the call is in progress, or if it never finished.</summary>
    public AttemptOutcome? Outcome { get; private set; }

    /// <summary>Why the issuer declined, when <see cref="Outcome"/> is Declined.</summary>
    public string? Reason { get; private set; }

    /// <summary>
    /// The processor's own id for the payment, when it gives one: what its panel shows, and how it wants later
    /// operations to name it. <see cref="Id"/> stays the idempotency key (D-057).
    /// </summary>
    public string? ProcessorPaymentId { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>
    /// How long the processor took to answer, in whole milliseconds; null until it answers. Stored, not worked out
    /// from the two times, so reports can add it up in plain SQL on every database (D-042).
    /// </summary>
    public long? DurationMs { get; private set; }

    internal void Identify(string processorPaymentId)
    {
        if (!Payment.IsValidProcessorPaymentId(processorPaymentId))
        {
            throw new ArgumentException(
                $"A processor's payment id has 1 to {Payment.MaxProcessorPaymentIdLength} visible ASCII characters, with no spaces.",
                nameof(processorPaymentId));
        }

        if (ProcessorPaymentId is not null && ProcessorPaymentId != processorPaymentId)
        {
            throw new InvalidOperationException($"Attempt {Number} already is another payment at its processor.");
        }

        ProcessorPaymentId = processorPaymentId;
    }

    internal void Complete(AttemptOutcome outcome, string? reason, DateTimeOffset now)
    {
        if (Outcome is not null)
        {
            throw new InvalidOperationException($"Attempt {Number} already has an outcome: {Outcome}.");
        }

        if (reason?.Length > Payment.MaxStatusReasonLength)
        {
            throw new ArgumentException($"The reason cannot be longer than {Payment.MaxStatusReasonLength} characters.", nameof(reason));
        }

        Outcome = outcome;
        Reason = reason;
        CompletedAt = now;

        // A clock that moved back between the two readings is not a negative duration.
        DurationMs = Math.Max(0, (long)(now - StartedAt).TotalMilliseconds);
    }
}

/// <summary>What a processor answered to an authorization attempt.</summary>
public enum AttemptOutcome
{
    Approved = 1,

    /// <summary>The issuer refused it. Not an outage: never retried elsewhere.</summary>
    Declined,

    /// <summary>Refused before processing: nothing was charged, so the next processor can be tried.</summary>
    Unavailable,

    /// <summary>No answer in time: it may have charged.</summary>
    Timeout,

    /// <summary>A failure after the request was sent, or an answer not understood: it may have charged.</summary>
    Error,
}
