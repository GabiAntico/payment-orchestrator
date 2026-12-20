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
/// Permission to send one attempt to a processor, from <see cref="ProcessorCircuitBreaker.TryAcquire"/>.
/// Its answer is reported with the lease, so an answer from before the circuit changed state is ignored.
/// </summary>
/// <param name="Generation">The circuit's state change the lease belongs to.</param>
public readonly record struct CircuitLease(string Processor, long Generation);

/// <summary>
/// One circuit per processor, in memory (each API instance has its own). A processor that keeps failing
/// is skipped for a while instead of making every payment wait for it, then tried again with a single
/// payment (D-026). Only authorizations use it: capture, void and refund must go to the payment's processor.
/// </summary>
/// <remarks>
/// Every state change starts a new generation. Answers and releases carry the generation of their lease,
/// and only those of the current one count: a slow call that started while the circuit was closed cannot
/// close it again once it opened, nor re-open it during a trial; only the trial decides a half-open circuit.
/// </remarks>
public sealed class ProcessorCircuitBreaker(IOptions<CircuitBreakerOptions> options, TimeProvider timeProvider)
{
    private readonly Dictionary<string, Circuit> circuits = new(StringComparer.Ordinal);

    /// <summary>
    /// A lease to send an attempt to the processor now, or null to skip it. A closed circuit always gives
    /// one; an open circuit whose time is up gives one, for the trial payment. Report its answer with
    /// <see cref="RecordSuccess"/> or <see cref="RecordFailure"/>, or <see cref="Release"/> it if unused.
    /// </summary>
    public CircuitLease? TryAcquire(string processor)
    {
        if (!options.Value.Enabled)
        {
            return new CircuitLease(processor, 0);
        }

        lock (circuits)
        {
            var circuit = CircuitOf(processor);
            var now = timeProvider.GetUtcNow();
            switch (circuit.State)
            {
                case CircuitState.Closed:
                    return new CircuitLease(processor, circuit.Generation);
                case CircuitState.Open when now >= circuit.OpenUntil:
                // A trial that never reported back (its request died) does not keep the circuit half-open forever.
                case CircuitState.HalfOpen when now >= circuit.OpenUntil:
                    circuit.ChangeTo(CircuitState.HalfOpen, openUntil: now + options.Value.OpenDuration);
                    return new CircuitLease(processor, circuit.Generation);
                default:
                    return null;
            }
        }
    }

    /// <summary>The processor answered (approved or declined): it works.</summary>
    public void RecordSuccess(CircuitLease lease)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        lock (circuits)
        {
            var circuit = CircuitOf(lease.Processor);
            if (lease.Generation != circuit.Generation)
            {
                return;
            }

            circuit.ConsecutiveFailures = 0;
            if (circuit.State == CircuitState.HalfOpen)
            {
                circuit.ChangeTo(CircuitState.Closed, openUntil: default);
            }
        }
    }

    /// <summary>The processor was unavailable, timed out or failed.</summary>
    public void RecordFailure(CircuitLease lease)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        lock (circuits)
        {
            var circuit = CircuitOf(lease.Processor);
            if (lease.Generation != circuit.Generation)
            {
                return;
            }

            circuit.ConsecutiveFailures++;
            if (circuit.State == CircuitState.HalfOpen || circuit.ConsecutiveFailures >= options.Value.FailureThreshold)
            {
                circuit.ChangeTo(CircuitState.Open, openUntil: timeProvider.GetUtcNow() + options.Value.OpenDuration);
            }
        }
    }

    /// <summary>A lease that will not be used after all. Only the trial lease matters: its circuit lets the next payment try.</summary>
    public void Release(CircuitLease lease)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        lock (circuits)
        {
            var circuit = CircuitOf(lease.Processor);
            if (lease.Generation == circuit.Generation && circuit.State == CircuitState.HalfOpen)
            {
                circuit.ChangeTo(CircuitState.Open, openUntil: timeProvider.GetUtcNow());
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
        public CircuitState State { get; private set; } = CircuitState.Closed;

        public long Generation { get; private set; }

        public int ConsecutiveFailures { get; set; }

        public DateTimeOffset OpenUntil { get; private set; }

        public void ChangeTo(CircuitState state, DateTimeOffset openUntil)
        {
            State = state;
            OpenUntil = openUntil;
            ConsecutiveFailures = 0;
            Generation++;
        }
    }
}
