using System.Globalization;
using PaymentOrchestrator.Application.Reconciliation;

namespace PaymentOrchestrator.Api.Simulator;

/// <summary>
/// What the simulated processors publish, to look at in a demo (D-033). Not the orchestrator's API: a real
/// processor would drop these files on its own server. Mapped only in Development, because it shows every
/// merchant's operations and has no authentication.
/// </summary>
public static class SimulatorEndpoints
{
    public static IEndpointRouteBuilder MapSimulatorEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/simulator/{processor}/settlements/{day}", GetSettlementFileAsync)
            .AllowAnonymous()
            .ExcludeFromDescription();
        return app;
    }

    private static async Task<IResult> GetSettlementFileAsync(
        string processor, string day, ISettlementFiles settlementFiles, CancellationToken cancellationToken)
    {
        if (!DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The day must be yyyy-MM-dd.");
        }

        var file = await settlementFiles.GetAsync(processor, date, cancellationToken);
        return file is null
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"There is no processor '{processor}'.")
            : Results.Text(file, "text/csv; charset=utf-8");
    }
}
