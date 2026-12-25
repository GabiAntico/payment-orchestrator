using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Application.Metrics;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Api.Processors;

[ApiController]
[Route("api/v1/processors")]
[Produces("application/json")]
public sealed class ProcessorsController(
    ProcessorRouter processors, ProcessorCircuitBreaker circuitBreaker, ProcessorMetricsService metrics, TimeProvider timeProvider)
    : ControllerBase
{
    private const int DefaultDays = 7;

    /// <summary>The processors payments can be sent to: currencies, fees and circuit state.</summary>
    /// <remarks>
    /// Without routing rules, a payment goes to the cheapest processor that accepts its currency (D-023).
    /// A processor whose circuit is Open is skipped for now (D-026); each API instance has its own circuits.
    /// </remarks>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ProcessorResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public IReadOnlyList<ProcessorResponse> List() =>
        [.. processors.Profiles.Select(profile => ProcessorResponse.From(profile, circuitBreaker.StateOf(profile.Name)))];

    /// <summary>How each processor did with the merchant's payments: outcomes, approval and failure rates, latency.</summary>
    /// <remarks>
    /// Counts the attempts of the payments created on the UTC days <c>from</c> to <c>to</c> (both included,
    /// <c>yyyy-MM-dd</c>, at most 92 days); by default the last 7 days, today included (D-042).
    /// </remarks>
    [HttpGet("metrics")]
    [ProducesResponseType<ProcessorMetricsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<ProcessorMetricsResponse>> Metrics(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken cancellationToken)
    {
        var last = to ?? DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var first = from ?? (last.DayNumber < DefaultDays - 1 ? DateOnly.MinValue : last.AddDays(-(DefaultDays - 1)));
        if (first > last)
        {
            ModelState.AddModelError(nameof(to), "The last day cannot be before the first one.");
            return ValidationProblem(ModelState);
        }

        if (last.DayNumber - first.DayNumber >= ProcessorMetricsService.MaxDays)
        {
            ModelState.AddModelError(nameof(from), $"At most {ProcessorMetricsService.MaxDays} days.");
            return ValidationProblem(ModelState);
        }

        return ProcessorMetricsResponse.For(await metrics.GetAsync(User.GetMerchantId(), first, last, cancellationToken));
    }
}

/// <param name="Name">The id used in payments and routing rules, such as <c>alpha</c>.</param>
/// <param name="FeeBasisPoints">The percentage fee in hundredths of a percent: 190 is 1.9 %. Null when it is not known here.</param>
/// <param name="FixedFees">A fee per payment on top of the percentage, by currency, in minor units.</param>
/// <param name="TakesOnlyOwnTokens">
/// True when it takes the payments made with its own card form, and only those: routing rules cannot name it.
/// </param>
/// <param name="Circuit">Open: skipped for now because it kept failing. HalfOpen: the next payment tries it again.</param>
public sealed record ProcessorResponse(
    string Name,
    IReadOnlyList<Currency> Currencies,
    int? FeeBasisPoints,
    IReadOnlyList<FixedFeeResponse> FixedFees,
    bool TakesOnlyOwnTokens,
    CircuitState Circuit)
{
    public static ProcessorResponse From(ProcessorProfile profile, CircuitState circuit) =>
        new(
            profile.Name,
            [.. profile.Currencies.Order()],
            profile.FeeBasisPoints,
            [.. profile.FixedFees.OrderBy(fee => fee.Key).Select(fee => new FixedFeeResponse(fee.Value, fee.Key))],
            profile.TakesOnlyOwnTokens,
            circuit);
}

/// <param name="Amount">In minor units: 30 is 0.30.</param>
public sealed record FixedFeeResponse(long Amount, Currency Currency);
