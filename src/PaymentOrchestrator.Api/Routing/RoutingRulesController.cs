using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Application.Routing;
using PaymentOrchestrator.Domain.Routing;

namespace PaymentOrchestrator.Api.Routing;

[ApiController]
[Route("api/v1/routing-rules")]
[Produces("application/json")]
public sealed class RoutingRulesController(RoutingService routing) : ControllerBase
{
    /// <summary>The merchant's routing rules, in the order they are evaluated.</summary>
    /// <remarks>
    /// The <c>ETag</c> header is the rules' revision. Send it back as <c>If-Match</c> when replacing them, so a
    /// change made by someone else in the meantime is not undone (D-041).
    /// </remarks>
    [HttpGet]
    [ProducesResponseType<RoutingRulesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<RoutingRulesResponse> Get(CancellationToken cancellationToken)
    {
        var rules = await routing.FindAsync(User.GetMerchantId(), cancellationToken);
        SetETag(rules);
        return RoutingRulesResponse.From(rules);
    }

    /// <summary>Replaces all of the merchant's routing rules at once.</summary>
    /// <remarks>
    /// The first rule that matches a payment chooses its processors, in the rule's order; without a
    /// match, the payment goes to the cheapest processor that accepts its currency. Send an empty list
    /// to go back to that default (D-024).
    ///
    /// With <c>If-Match</c> set to the <c>ETag</c> of the rules that were edited, the rules are replaced only if
    /// nobody replaced them since; otherwise the answer is 412 and nothing changes (D-041). Without it, the rules
    /// are replaced whatever they are.
    /// </remarks>
    [HttpPut]
    [ProducesResponseType<RoutingRulesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<RoutingRulesResponse>> Replace(
        ReplaceRoutingRulesRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        CancellationToken cancellationToken)
    {
        if (!TryReadRevision(ifMatch, out var expectedRevision))
        {
            ModelState.AddModelError("If-Match", "If-Match must be one ETag of GET /api/v1/routing-rules, such as \"3\", or *.");
            return ValidationProblem(ModelState);
        }

        // Each rule checks itself; a broken one is a 422 with its code (DomainExceptionHandler).
        var rules = request.Rules.Select(rule => rule.ToRule()).ToList();
        var saved = await routing.ReplaceAsync(User.GetMerchantId(), rules, expectedRevision, cancellationToken);
        SetETag(saved);
        return RoutingRulesResponse.From(saved);
    }

    // A strong entity tag, the revision in quotes: "3".
    private void SetETag(MerchantRouting? rules) =>
        Response.Headers.ETag = string.Create(CultureInfo.InvariantCulture, $"\"{MerchantRouting.RevisionOf(rules)}\"");

    // Absent or "*": replace whatever is saved. Otherwise one strong tag as GET sends it. A weak tag (W/"3")
    // never matches when changing a resource, and a list of tags is not something this API hands out.
    private static bool TryReadRevision(string? ifMatch, out int? revision)
    {
        revision = null;
        var value = ifMatch?.Trim();
        if (string.IsNullOrEmpty(value) || value == "*")
        {
            return true;
        }

        if (value.Length > 2 && value[0] == '"' && value[^1] == '"'
            && int.TryParse(value.AsSpan(1, value.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            revision = parsed;
            return true;
        }

        return false;
    }
}
