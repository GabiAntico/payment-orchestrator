using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Application.Routing;

namespace PaymentOrchestrator.Api.Routing;

[ApiController]
[Route("api/v1/routing-rules")]
[Produces("application/json")]
public sealed class RoutingRulesController(RoutingService routing) : ControllerBase
{
    /// <summary>The merchant's routing rules, in the order they are evaluated.</summary>
    [HttpGet]
    [ProducesResponseType<RoutingRulesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<RoutingRulesResponse> Get(CancellationToken cancellationToken) =>
        RoutingRulesResponse.From(await routing.FindAsync(User.GetMerchantId(), cancellationToken));

    /// <summary>Replaces all of the merchant's routing rules at once.</summary>
    /// <remarks>
    /// The first rule that matches a payment chooses its processors, in the rule's order; without a
    /// match, the payment goes to the cheapest processor that accepts its currency. Send an empty list
    /// to go back to that default (D-024).
    /// </remarks>
    [HttpPut]
    [ProducesResponseType<RoutingRulesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<RoutingRulesResponse> Replace(ReplaceRoutingRulesRequest request, CancellationToken cancellationToken)
    {
        // Each rule checks itself; a broken one is a 422 with its code (DomainExceptionHandler).
        var rules = request.Rules.Select(rule => rule.ToRule()).ToList();
        return RoutingRulesResponse.From(await routing.ReplaceAsync(User.GetMerchantId(), rules, cancellationToken));
    }
}
