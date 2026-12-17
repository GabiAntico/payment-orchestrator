using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Api.Processors;

[ApiController]
[Route("api/v1/processors")]
[Produces("application/json")]
public sealed class ProcessorsController(ProcessorRouter processors, ProcessorCircuitBreaker circuitBreaker) : ControllerBase
{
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
}

/// <param name="Name">The id used in payments and routing rules, such as <c>alpha</c>.</param>
/// <param name="FeeBasisPoints">The percentage fee in hundredths of a percent: 190 is 1.9 %.</param>
/// <param name="FixedFees">A fee per payment on top of the percentage, by currency, in minor units.</param>
/// <param name="Circuit">Open: skipped for now because it kept failing. HalfOpen: the next payment tries it again.</param>
public sealed record ProcessorResponse(
    string Name,
    IReadOnlyList<Currency> Currencies,
    int FeeBasisPoints,
    IReadOnlyList<FixedFeeResponse> FixedFees,
    CircuitState Circuit)
{
    public static ProcessorResponse From(ProcessorProfile profile, CircuitState circuit) =>
        new(
            profile.Name,
            [.. profile.Currencies.Order()],
            profile.FeeBasisPoints,
            [.. profile.FixedFees.OrderBy(fee => fee.Key).Select(fee => new FixedFeeResponse(fee.Value, fee.Key))],
            circuit);
}

/// <param name="Amount">In minor units: 30 is 0.30.</param>
public sealed record FixedFeeResponse(long Amount, Currency Currency);
