using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Application.Overview;

namespace PaymentOrchestrator.Api.Overview;

[ApiController]
[Route("api/v1/overview")]
[Produces("application/json")]
public sealed class OverviewController(MerchantOverviewService overview, TimeProvider timeProvider) : ControllerBase
{
    private const int DefaultDays = 7;

    /// <summary>The merchant's activity at a glance: payments by status, approval rate, money by currency, discrepancies.</summary>
    /// <remarks>
    /// Counts the payments created on the UTC days <c>from</c> to <c>to</c> (both included, <c>yyyy-MM-dd</c>, at
    /// most 92 days), in their status now, and the discrepancies of those settlement days; by default the last 7
    /// days, today included (D-048).
    /// </remarks>
    [HttpGet]
    [ProducesResponseType<OverviewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<OverviewResponse>> Get(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken cancellationToken)
    {
        var last = to ?? DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var first = from ?? (last.DayNumber < DefaultDays - 1 ? DateOnly.MinValue : last.AddDays(-(DefaultDays - 1)));
        if (first > last)
        {
            ModelState.AddModelError(nameof(to), "The last day cannot be before the first one.");
            return ValidationProblem(ModelState);
        }

        if (last.DayNumber - first.DayNumber >= MerchantOverviewService.MaxDays)
        {
            ModelState.AddModelError(nameof(from), $"At most {MerchantOverviewService.MaxDays} days.");
            return ValidationProblem(ModelState);
        }

        return OverviewResponse.For(await overview.GetAsync(User.GetMerchantId(), first, last, cancellationToken));
    }
}
