using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Application.Webhooks;

namespace PaymentOrchestrator.Api.Webhooks;

[ApiController]
[Route("api/v1/webhook-endpoint")]
[Produces("application/json")]
public sealed class WebhookEndpointController(WebhookEndpointService endpoints) : ControllerBase
{
    /// <summary>Where the merchant receives its payment events.</summary>
    [HttpGet]
    [ProducesResponseType<WebhookEndpointResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<WebhookEndpointResponse>> Get(CancellationToken cancellationToken)
    {
        var endpoint = await endpoints.FindAsync(User.GetMerchantId(), cancellationToken);

        return endpoint is null ? NotFound() : WebhookEndpointResponse.From(endpoint);
    }

    /// <summary>Sets where the merchant receives its payment events.</summary>
    /// <remarks>
    /// The first call creates the endpoint and answers <c>201</c> with its <c>secret</c>, shown only then.
    /// Later calls change the URL and keep the secret (<c>200</c>). The URL must use https and point to a
    /// public host: private networks are refused (D-029).
    /// </remarks>
    [HttpPut]
    [ProducesResponseType<WebhookEndpointResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<WebhookEndpointResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<WebhookEndpointResponse>> Set(SetWebhookEndpointRequest request, CancellationToken cancellationToken)
    {
        // A URL that is not allowed is a 422 with the code webhook.invalid_url (DomainExceptionHandler).
        var result = await endpoints.SetAsync(User.GetMerchantId(), request.Url, cancellationToken);

        return result.Created
            ? CreatedAtAction(nameof(Get), WebhookEndpointResponse.From(result.Endpoint, withSecret: true))
            : WebhookEndpointResponse.From(result.Endpoint);
    }

    /// <summary>Stops delivering payment events to the merchant.</summary>
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Delete(CancellationToken cancellationToken) =>
        await endpoints.DeleteAsync(User.GetMerchantId(), cancellationToken) ? NoContent() : NotFound();
}
