using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Api.Processors;

[ApiController]
[Route("api/v1/processors")]
[Produces("application/json")]
public sealed class ProcessorsController(ProcessorRouter processors) : ControllerBase
{
    /// <summary>The processors payments can be sent to, with the currencies they accept and their fees.</summary>
    /// <remarks>
    /// Without routing rules, a payment goes to the cheapest processor that accepts its currency (D-023).
    /// </remarks>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ProcessorResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public IReadOnlyList<ProcessorResponse> List() => [.. processors.Profiles.Select(ProcessorResponse.From)];
}

/// <param name="Name">The id used in payments and routing rules, such as <c>alpha</c>.</param>
/// <param name="FeeBasisPoints">The percentage fee in hundredths of a percent: 190 is 1.9 %.</param>
/// <param name="FixedFees">A fee per payment on top of the percentage, by currency, in minor units.</param>
public sealed record ProcessorResponse(
    string Name, IReadOnlyList<Currency> Currencies, int FeeBasisPoints, IReadOnlyList<FixedFeeResponse> FixedFees)
{
    public static ProcessorResponse From(ProcessorProfile profile) =>
        new(
            profile.Name,
            [.. profile.Currencies.Order()],
            profile.FeeBasisPoints,
            [.. profile.FixedFees.OrderBy(fee => fee.Key).Select(fee => new FixedFeeResponse(fee.Value, fee.Key))]);
}

/// <param name="Amount">In minor units: 30 is 0.30.</param>
public sealed record FixedFeeResponse(long Amount, Currency Currency);
