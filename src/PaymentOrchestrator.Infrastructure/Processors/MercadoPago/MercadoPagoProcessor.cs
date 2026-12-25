using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Infrastructure.Processors.MercadoPago;

/// <summary>
/// Mercado Pago (Argentina), meant for its test mode: credit cards in pesos, through its Orders API (D-058).
/// </summary>
/// <remarks>
/// <para>
/// A payment is one order, whose external reference and idempotency key are the attempt's id. What an answer means
/// comes from the state of the order in it, not from the HTTP status. When the state is not clear, the authorization
/// has no known outcome, and the status query finds the order later.
/// </para>
/// <para>
/// Mercado Pago does not repeat its answer for a repeated idempotency key: it refuses the request (<c>409</c>). So
/// after a capture, a cancel or a refund that did not answer with the order done, the order is read again.
/// </para>
/// </remarks>
internal sealed partial class MercadoPagoProcessor(MercadoPagoOrders orders, ILogger<MercadoPagoProcessor> logger) : IPaymentProcessor
{
    public const string Name = "mercadopago";

    /// <summary>Its tokens are <c>mp:visa:…</c>: the card's brand, as Mercado Pago names it, and the token its form made.</summary>
    public const string TokenPrefix = "mp";

    // Reasons the simulated processors give too, so merchants know them already.
    private const string InsufficientFunds = "insufficient_funds";
    private const string CardBlocked = "card_blocked";
    private const string InvalidCardToken = "invalid_card_token";
    private const string Canceled = "canceled";

    // Around the time of the request, wide enough for two clocks that disagree. At most 30 days in all.
    private static readonly TimeSpan SearchBefore = TimeSpan.FromHours(1);
    private static readonly TimeSpan SearchAfter = TimeSpan.FromDays(1);

    private enum OrderState
    {
        /// <summary>Not a final state, or one this code does not know.</summary>
        Unclear,
        Reserved,
        Collected,
        Refunded,
        Released,
        Rejected,
    }

    /// <summary>Its fee depends on the account's agreement, so it is not known here. It cancels an order not captured in 5 days.</summary>
    public ProcessorProfile Profile { get; } = new(
        Name, new HashSet<Currency> { Currency.ARS }, FeeBasisPoints: null, new Dictionary<Currency, long>(), TokenPrefix)
    {
        AuthorizationLifetime = TimeSpan.FromDays(5),
        PublishesSettlementFiles = false,
    };

    public async Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var card = CardToken().Match(request.PaymentMethodToken);
        if (!card.Success)
        {
            return new(AuthorizationOutcome.Declined, InvalidCardToken);
        }

        var reference = ReferenceOf(request.AttemptId);
        OrderAnswer answer;
        try
        {
            answer = await orders.CreateAsync(
                NewOrder.ForCard(reference, Decimals(request.Amount), card.Groups["method"].Value, card.Groups["token"].Value),
                reference,
                cancellationToken);
        }
        catch (HttpRequestException exception) when (NeverSent(exception))
        {
            logger.LogWarning("Mercado Pago could not be reached: {Error}.", exception.HttpRequestError);
            return new(AuthorizationOutcome.Unavailable);
        }

        if (answer.Order is { } order)
        {
            return StateOf(order) switch
            {
                OrderState.Reserved or OrderState.Collected => new(AuthorizationOutcome.Approved, ProcessorPaymentId: order.Id),
                OrderState.Rejected => new(AuthorizationOutcome.Declined, ReasonOf(order), order.Id),
                OrderState.Released => new(AuthorizationOutcome.Declined, Canceled, order.Id),

                // Under review, for example: it may still be approved.
                _ => new(AuthorizationOutcome.Timeout, ProcessorPaymentId: order.Id),
            };
        }

        LogRefused("create", reference, answer);
        return answer.Status switch
        {
            // The card's token was used or is too old.
            HttpStatusCode.Gone => new(AuthorizationOutcome.Declined, InvalidCardToken),

            // Refused before making an order: nothing was reserved.
            HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound
                or HttpStatusCode.UnprocessableEntity or HttpStatusCode.TooManyRequests => new(AuthorizationOutcome.Unavailable),

            // An order may have been made: its own failure, a key it already knows, an answer not understood.
            _ => new(AuthorizationOutcome.Timeout),
        };
    }

    public async Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Order? order;
        if (query.ProcessorPaymentId is { } orderId)
        {
            order = (await orders.GetAsync(orderId, cancellationToken)).Order;
        }
        else
        {
            var reference = ReferenceOf(query.AuthorizationId);
            var found = await orders.SearchAsync(
                reference, query.RequestedAt - SearchBefore, query.RequestedAt + SearchAfter, cancellationToken);
            var matching = found?.Where(candidate => candidate.ExternalReference == reference).ToList();
            if (matching is { Count: 0 })
            {
                return new(AuthorizationStatus.NotFound);
            }

            // Never more than one, because the reference is the idempotency key too. If there are, a person has to look.
            order = matching is { Count: 1 } ? matching[0] : null;
        }

        if (order is null)
        {
            logger.LogWarning("Mercado Pago did not say what it did with payment attempt {AttemptId}.", query.AuthorizationId);
            return new(AuthorizationStatus.Pending);
        }

        return StateOf(order) switch
        {
            OrderState.Reserved or OrderState.Collected => new(AuthorizationStatus.Approved, ProcessorPaymentId: order.Id),
            OrderState.Rejected => new(AuthorizationStatus.Declined, ReasonOf(order), order.Id),
            OrderState.Released => new(AuthorizationStatus.Declined, Canceled, order.Id),

            // Still being decided. An order refunded by hand waits for a person too.
            _ => new(AuthorizationStatus.Pending, ProcessorPaymentId: order.Id),
        };
    }

    public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
        ChangeAsync("capture", request, orders.CaptureAsync, OrderState.Collected, cancellationToken);

    public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
        ChangeAsync("cancel", request, orders.CancelAsync, OrderState.Released, cancellationToken);

    /// <remarks>
    /// What the order has refunded is compared with what it should have after this refund. So a refund whose answer was
    /// lost is seen as done, and is not done again.
    /// </remarks>
    public async Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ProcessorPaymentId is not { } orderId)
        {
            return NoOrder("refund", request.AuthorizationId);
        }

        var before = await orders.GetAsync(orderId, cancellationToken);
        if (before.Order is not { } order)
        {
            LogRefused("refund", orderId, before);
            return false;
        }

        if (HasRefunded(order, request.RefundedInTotal))
        {
            return true;
        }

        RefundedPayment? partial = null;
        if (request.Amount != request.RefundedInTotal || order.TotalAmount != Units(request.Amount))
        {
            if (order.Transactions?.Payments is not [{ Id: { } paymentId }, ..])
            {
                return NoOrder("refund", request.AuthorizationId);
            }

            partial = new(paymentId, Decimals(request.Amount));
        }

        var answer = await orders.RefundAsync(orderId, KeyOf(request), partial, cancellationToken);
        if (answer.IsSuccess)
        {
            // It made the refund, unless it says that the refund failed.
            return answer.Order?.Transactions?.Refunds is not { Count: > 0 } refunds || refunds.Any(IsGood);
        }

        LogRefused("refund", orderId, answer);
        return (await orders.GetAsync(orderId, cancellationToken)).Order is { } after && HasRefunded(after, request.RefundedInTotal);
    }

    // Collecting and releasing can only happen once per order, so each call has a key of its own: with the same key, a
    // call that failed could never be tried again.
    private async Task<bool> ChangeAsync(
        string operation,
        PaymentOperationRequest request,
        Func<string, string, CancellationToken, Task<OrderAnswer>> change,
        OrderState done,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ProcessorPaymentId is not { } orderId)
        {
            return NoOrder(operation, request.AuthorizationId);
        }

        var answer = await change(orderId, Guid.NewGuid().ToString(), cancellationToken);
        if (answer.Order is { } changed && StateOf(changed) == done)
        {
            return true;
        }

        LogRefused(operation, orderId, answer);
        return (await orders.GetAsync(orderId, cancellationToken)).Order is { } order && StateOf(order) == done;
    }

    // Every authorized payment has its order's id: one without it was saved by something else, and needs a person.
    private bool NoOrder(string operation, Guid authorizationId)
    {
        logger.LogError("The {Operation} of payment attempt {AttemptId} has no Mercado Pago order to name.", operation, authorizationId);
        return false;
    }

    // Codes only: the messages may repeat what was sent.
    private void LogRefused(string operation, string order, OrderAnswer answer) =>
        logger.LogWarning(
            "Mercado Pago did not confirm the {Operation} of {Order}: HTTP {Status}, {Codes}, request {RequestId}.",
            operation,
            order,
            (int)answer.Status,
            answer.ErrorCodes.Count == 0 ? "no error code" : string.Join(", ", answer.ErrorCodes),
            answer.RequestId ?? "without an id");

    private static OrderState StateOf(Order order) => (order.Status, order.StatusDetail) switch
    {
        ("action_required", "waiting_capture") => OrderState.Reserved,
        ("processed", _) => OrderState.Collected,
        ("refunded", _) => OrderState.Refunded,
        ("canceled" or "expired", _) => OrderState.Released,
        ("failed", _) => OrderState.Rejected,
        _ => OrderState.Unclear,
    };

    // The payment's own detail, when it has one, says more than the order's.
    private static string? ReasonOf(Order order)
    {
        var detail = order.Transactions?.Payments is [{ StatusDetail: { } own }, ..] ? own : order.StatusDetail;
        return detail switch
        {
            "insufficient_amount" or "card_insufficient_amount" => InsufficientFunds,
            "card_disabled" => CardBlocked,
            _ => detail,
        };
    }

    private static bool HasRefunded(Order order, Money total) =>
        StateOf(order) == OrderState.Refunded
        || (order.Transactions?.Refunds ?? []).Where(IsGood).Sum(refund => refund.Amount ?? 0) >= Units(total);

    private static bool IsGood(OrderRefund refund) => refund.Status != "failed";

    // The request never left: the name was not found, or no connection was made.
    private static bool NeverSent(HttpRequestException exception) =>
        exception.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
            or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError;

    private static string ReferenceOf(Guid attemptId) => attemptId.ToString();

    // The merchant's key can be longer than Mercado Pago's limit, and two merchants may use the same one.
    private static string KeyOf(RefundRequest request) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{request.AuthorizationId:N}|{request.IdempotencyKey}")));

    private static decimal Units(Money amount) => amount.Amount / 100m;

    private static string Decimals(Money amount) => Units(amount).ToString("0.00", CultureInfo.InvariantCulture);

    [GeneratedRegex("^mp:(?<method>[a-z0-9_]{2,20}):(?<token>[A-Za-z0-9]{32,33})$")]
    private static partial Regex CardToken();
}
