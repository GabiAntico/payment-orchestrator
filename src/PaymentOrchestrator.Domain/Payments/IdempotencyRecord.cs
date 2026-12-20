using System.Diagnostics.CodeAnalysis;

namespace PaymentOrchestrator.Domain.Payments;

/// <summary>
/// A merchant's <c>Idempotency-Key</c>: the request it was first used with and the payment that
/// request created. A retry with the same key gets that payment back instead of a second charge.
/// </summary>
public sealed class IdempotencyRecord
{
    public const int MaxKeyLength = 255;

    /// <summary>
    /// A request still unfinished after this long has stopped (it crashed, or saving its result failed):
    /// processor calls time out well before it.
    /// </summary>
    public static readonly TimeSpan AbandonedAfter = TimeSpan.FromMinutes(2);

    // Used by Start and by EF Core, which binds constructor parameters to properties by name.
    private IdempotencyRecord(Guid merchantId, string key, string requestHash, Guid paymentId, DateTimeOffset createdAt)
    {
        MerchantId = merchantId;
        Key = key;
        RequestHash = requestHash;
        PaymentId = paymentId;
        CreatedAt = createdAt;
    }

    public Guid MerchantId { get; private set; }

    public string Key { get; private set; }

    /// <summary>A fingerprint of the first request, to recognize a different request reusing the key.</summary>
    public string RequestHash { get; private set; }

    /// <summary>The payment the first request created, or refunded.</summary>
    public Guid PaymentId { get; private set; }

    /// <summary>The refund the first request created, when the key was used for a refund.</summary>
    public Guid? RefundId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>When the first request finished. Until then, the key is in use.</summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>
    /// 1 to <see cref="MaxKeyLength"/> visible ASCII characters, without spaces: enough for UUIDs and order ids,
    /// and stored and compared byte for byte by every database, so two different keys never collide.
    /// </summary>
    public static bool IsValidKey([NotNullWhen(true)] string? key) =>
        key is { Length: > 0 and <= MaxKeyLength } && key.All(character => character is >= '!' and <= '~');

    /// <summary>Records the key when its first request creates the payment, before the processor is called.</summary>
    public static IdempotencyRecord Start(Guid merchantId, string key, string requestHash, Guid paymentId, DateTimeOffset now)
    {
        if (merchantId == Guid.Empty || paymentId == Guid.Empty)
        {
            throw new ArgumentException("An idempotency key belongs to a merchant and a payment.");
        }

        if (!IsValidKey(key))
        {
            throw new ArgumentException($"The idempotency key must have 1 to {MaxKeyLength} visible ASCII characters.", nameof(key));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(requestHash);

        return new IdempotencyRecord(merchantId, key, requestHash, paymentId, now);
    }

    /// <summary>
    /// Records the key of a refund. It is saved together with the refund, once the processor confirmed
    /// it, so it is completed from the start.
    /// </summary>
    public static IdempotencyRecord ForRefund(
        Guid merchantId, string key, string requestHash, Guid paymentId, Guid refundId, DateTimeOffset now)
    {
        if (refundId == Guid.Empty)
        {
            throw new ArgumentException("A refund key belongs to a refund.", nameof(refundId));
        }

        var record = Start(merchantId, key, requestHash, paymentId, now);
        record.RefundId = refundId;
        record.CompletedAt = now;
        return record;
    }

    /// <summary>The first request finished: from now on, retries get its payment back.</summary>
    public void Complete(DateTimeOffset now)
    {
        if (CompletedAt is not null)
        {
            throw new InvalidOperationException("The idempotency key is already completed.");
        }

        CompletedAt = now;
    }

    /// <summary>What to do with a new request that reuses this key.</summary>
    public IdempotencyCheck Check(string requestHash, DateTimeOffset now) =>
        !string.Equals(requestHash, RequestHash, StringComparison.Ordinal) ? IdempotencyCheck.DifferentRequest
        : CompletedAt is not null ? IdempotencyCheck.Replay
        : now - CreatedAt >= AbandonedAfter ? IdempotencyCheck.Abandoned
        : IdempotencyCheck.InProgress;
}

/// <summary>The answer to a request that reuses an idempotency key.</summary>
public enum IdempotencyCheck
{
    /// <summary>Same request, already finished: return its payment, charge nothing.</summary>
    Replay = 1,

    /// <summary>Same request, still being processed: the client must retry later.</summary>
    InProgress,

    /// <summary>Same request, unfinished for longer than <see cref="IdempotencyRecord.AbandonedAfter"/>: it stopped.</summary>
    Abandoned,

    /// <summary>The key was used for a different request: a client bug, never processed.</summary>
    DifferentRequest,
}
