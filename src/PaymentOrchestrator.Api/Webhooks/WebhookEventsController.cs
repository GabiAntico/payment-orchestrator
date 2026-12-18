using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Application.Webhooks;
using PaymentOrchestrator.Domain.Webhooks;

namespace PaymentOrchestrator.Api.Webhooks;

[ApiController]
[Route("api/v1/webhook-events")]
[Produces("application/json")]
public sealed class WebhookEventsController(WebhookDeliveryService deliveries) : ControllerBase
{
    public const int MaxPageSize = 100;

    /// <summary>The merchant's webhook deliveries, newest first.</summary>
    /// <remarks>Filter by <c>status</c>, for example <c>Failed</c> to find the dead ones. Page with <c>after</c>: the <c>nextAfter</c> of the previous page.</remarks>
    [HttpGet]
    [ProducesResponseType<WebhookEventDeliveryPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<WebhookEventDeliveryPage>> List(
        [FromQuery] WebhookDeliveryStatus? status,
        [FromQuery] Guid? after,
        [FromQuery, Range(1, MaxPageSize)] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        // One more than asked: if it comes, there is a next page.
        var found = await deliveries.ListAsync(User.GetMerchantId(), status, after, limit + 1, cancellationToken);
        var items = found.Take(limit).Select(WebhookEventDeliveryResponse.From).ToList();

        return new WebhookEventDeliveryPage(items, found.Count > limit ? items[^1].EventId : null);
    }

    /// <summary>How the delivery of one payment event is going.</summary>
    [HttpGet("{eventId:guid}")]
    [ProducesResponseType<WebhookEventDeliveryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<WebhookEventDeliveryResponse>> Get(Guid eventId, CancellationToken cancellationToken)
    {
        var found = await deliveries.FindAsync(User.GetMerchantId(), eventId, cancellationToken);

        return found is null ? NotFound() : WebhookEventDeliveryResponse.From(found);
    }

    /// <summary>Sends a payment event again, with a new set of attempts.</summary>
    /// <remarks>
    /// For a delivery that failed (dead), was skipped, or succeeded but was lost on the merchant's side. The
    /// event goes out within seconds with the same <c>webhook-id</c>. A pending delivery is refused (<c>409</c>):
    /// it goes out anyway. A merchant without an endpoint is refused too (<c>422</c>).
    /// </remarks>
    [HttpPost("{eventId:guid}/redeliver")]
    [ProducesResponseType<WebhookEventDeliveryResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<WebhookEventDeliveryResponse>> Redeliver(Guid eventId, CancellationToken cancellationToken)
    {
        var found = await deliveries.RedeliverAsync(User.GetMerchantId(), eventId, cancellationToken);

        return found is null
            ? NotFound()
            : AcceptedAtAction(nameof(Get), new { eventId }, WebhookEventDeliveryResponse.From(found));
    }
}
