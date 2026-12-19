namespace PaymentOrchestrator.Application.Reconciliation;

/// <summary>Where the processors' settlement files come from (D-033): here, the simulators.</summary>
public interface ISettlementFiles
{
    /// <summary>
    /// The settlement file of <paramref name="processor"/> for <paramref name="day"/> (UTC), or null when
    /// there is no such processor. A day that has not ended yet gives the lines settled so far.
    /// </summary>
    Task<string?> GetAsync(string processor, DateOnly day, CancellationToken cancellationToken);
}
