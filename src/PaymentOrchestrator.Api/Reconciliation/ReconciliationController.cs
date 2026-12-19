using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Reconciliation;

namespace PaymentOrchestrator.Api.Reconciliation;

[ApiController]
[Route("api/v1/reconciliation")]
[Produces("application/json")]
public sealed class ReconciliationController(DiscrepancyService discrepancies) : ControllerBase
{
    public const int MaxPageSize = 100;

    /// <summary>What reconciliation found about the merchant's payments, newest settlement day first.</summary>
    /// <remarks>
    /// Every processor's settlement file of each past day is compared with the orchestrator's records about an
    /// hour after the day ends (UTC). Filter by <c>kind</c> (for example <c>StatusMismatch</c>), <c>processor</c>,
    /// and settlement days <c>from</c> and <c>to</c> (inclusive, <c>yyyy-MM-dd</c>). Page with <c>after</c>: the
    /// <c>nextAfter</c> of the previous page.
    /// </remarks>
    [HttpGet("discrepancies")]
    [ProducesResponseType<DiscrepancyPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<DiscrepancyPage>> List(
        [FromQuery] DiscrepancyKind? kind,
        [FromQuery, StringLength(Payment.MaxProcessorLength)] string? processor,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] Guid? after,
        [FromQuery, Range(1, MaxPageSize)] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        if (from > to)
        {
            ModelState.AddModelError(nameof(to), "The last day cannot be before the first one.");
            return ValidationProblem(ModelState);
        }

        // One more than asked: if it comes, there is a next page.
        var found = await discrepancies.ListAsync(
            User.GetMerchantId(), new DiscrepancyFilter(kind, processor, from, to), after, limit + 1, cancellationToken);
        var items = found.Take(limit).Select(DiscrepancyResponse.From).ToList();

        return new DiscrepancyPage(items, found.Count > limit ? items[^1].Id : null);
    }

    /// <summary>One discrepancy about the merchant's payments.</summary>
    [HttpGet("discrepancies/{id:guid}")]
    [ProducesResponseType<DiscrepancyResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<DiscrepancyResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var found = await discrepancies.FindAsync(User.GetMerchantId(), id, cancellationToken);

        return found is null ? NotFound() : DiscrepancyResponse.From(found);
    }
}
