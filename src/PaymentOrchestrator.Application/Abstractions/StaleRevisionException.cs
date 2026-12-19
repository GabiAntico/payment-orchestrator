namespace PaymentOrchestrator.Application.Abstractions;

/// <summary>
/// The client changed a resource it read at an older revision: another change was saved since. Nothing was
/// saved; the client reads it again and decides (D-041).
/// </summary>
public sealed class StaleRevisionException(int expected, int current)
    : Exception($"The change was made on revision {expected}, but the resource is at revision {current}.")
{
    public int Expected { get; } = expected;

    public int Current { get; } = current;
}
