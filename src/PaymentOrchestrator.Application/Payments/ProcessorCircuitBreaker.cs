using Microsoft.Extensions.Options;

namespace PaymentOrchestrator.Application.Payments;

/// <summary>The circuit breaker's settings, in the <c>CircuitBreaker</c> section (D-026).</summary>
public sealed class CircuitBreakerOptions
{
    public const string SectionName = "CircuitBreaker";

    /// <summary>Off in the integration tests that do not test it, so failures in one test never skip processors in another.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Consecutive failures of a processor that open its circuit.</summary>
    public int FailureThreshold { get; set; } = 5;

    /// <summary>How long an open circuit skips its processor before one trial payment is let through.</summary>
    public TimeSpan OpenDuration { get; set; } = TimeSpan.FromSeconds(30);

    public bool IsValid => FailureThreshold is > 0 and <= 100 && OpenDuration > TimeSpan.Zero;
}

public enum CircuitState
{
    /// <summary>The processor is called normally.</summary>
    Closed = 1,

    /// <summary>The processor kept failing: it is skipped until the open duration ends.</summary>
    Open,

    /// <summary>One trial payment is going to the processor; the rest skip it until it answers.</summary>
    HalfOpen,
}

/// <summary>
/// One circuit per processor, in memory (each API instance has its own). A processor that keeps failing
/// is skipped for a while instead of making every payment wait for it, then tried again with a single
/// payment (D-026). Only authorizations use it: capture, void and refund must go to the payment's processor.
/// </summary>
public sealed class ProcessorCircuitBreaker(IOptions<CircuitBreakerOptions> options, TimeProvider timeProvider)
{
    private readonly Dictionary<string, Circuit> circuits = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether an attempt may go to the processor now. True for a closed circuit; for an open one whose
    /// time is up, true once, for the trial payment, which must then be recorded or released.
    /// </summary>
    public bool TryAcquire(string processor)
    {
        if (!options.Value.Enabled)
        {
            return true;
        }

        lock (circuits)
        {
            var circuit = CircuitOf(processor);
            var now = timeProvider.GetUtcNow();
            switch (circuit.State)
            {
                case CircuitState.Closed:
                    return true;
                case CircuitState.Open when now >= circuit.OpenUntil:
                // A trial that never reported back (its request died) does not keep the circuit half-open forever.
                case CircuitState.HalfOpen when now >= circuit.OpenUntil:
                    circuit.State = CircuitState.HalfOpen;
                    circuit.OpenUntil = now + options.Value.OpenDuration;
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>The processor answered (approved or declined): it works.</summary>
    public void RecordSuccess(string processor)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        lock (circuits)
        {
            var circuit = CircuitOf(processor);
            circuit.State = CircuitState.Closed;
            circuit.ConsecutiveFailures = 0;
        }
    }

    /// <summary>The processor was unavailable, timed out or failed.</summary>
    public void RecordFailure(string processor)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        lock (circuits)
        {
            var circuit = CircuitOf(processor);
            circuit.ConsecutiveFailures++;
            if (circuit.State == CircuitState.HalfOpen || circuit.ConsecutiveFailures >= options.Value.FailureThreshold)
            {
                circuit.State = CircuitState.Open;
                circuit.OpenUntil = timeProvider.GetUtcNow() + options.Value.OpenDuration;
            }
        }
    }

    /// <summary>An acquired attempt that will not be made after all: a half-open circuit gets its trial back.</summary>
    public void Release(string processor)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        lock (circuits)
        {
            var circuit = CircuitOf(processor);
            if (circuit.State == CircuitState.HalfOpen)
            {
                circuit.State = CircuitState.Open;
                circuit.OpenUntil = timeProvider.GetUtcNow();
            }
        }
    }

    /// <summary>The circuit's state now, as the next payment would see it.</summary>
    public CircuitState StateOf(string processor)
    {
        if (!options.Value.Enabled)
        {
            return CircuitState.Closed;
        }

        lock (circuits)
        {
            var circuit = CircuitOf(processor);
            return circuit.State == CircuitState.Open && timeProvider.GetUtcNow() >= circuit.OpenUntil
                ? CircuitState.HalfOpen
                : circuit.State;
        }
    }

    private Circuit CircuitOf(string processor)
    {
        if (!circuits.TryGetValue(processor, out var circuit))
        {
            circuit = new Circuit();
            circuits[processor] = circuit;
        }

        return circuit;
    }

    private sealed class Circuit
    {
        public CircuitState State { get; set; } = CircuitState.Closed;

        public int ConsecutiveFailures { get; set; }

        public DateTimeOffset OpenUntil { get; set; }
    }
}
