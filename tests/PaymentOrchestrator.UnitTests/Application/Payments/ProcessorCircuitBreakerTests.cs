using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Application.Payments;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Application.Payments;

public class ProcessorCircuitBreakerTests
{
    private static readonly TimeSpan OpenDuration = TimeSpan.FromSeconds(30);

    private readonly FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_circuit_opens_after_the_threshold_of_consecutive_failures()
    {
        var breaker = Breaker(threshold: 3);

        Fail(breaker, "alpha", 2);
        breaker.StateOf("alpha").ShouldBe(CircuitState.Closed);
        breaker.TryAcquire("alpha").ShouldNotBeNull();

        Fail(breaker, "alpha", 1);

        breaker.StateOf("alpha").ShouldBe(CircuitState.Open);
        breaker.TryAcquire("alpha").ShouldBeNull();
    }

    [Fact]
    public void A_success_resets_the_count_of_consecutive_failures()
    {
        var breaker = Breaker(threshold: 3);

        Fail(breaker, "alpha", 2);
        breaker.RecordSuccess(Acquire(breaker, "alpha"));
        Fail(breaker, "alpha", 2);

        breaker.StateOf("alpha").ShouldBe(CircuitState.Closed);
    }

    [Fact]
    public void Each_processor_has_its_own_circuit()
    {
        var breaker = Breaker(threshold: 1);

        Fail(breaker, "alpha", 1);

        breaker.TryAcquire("alpha").ShouldBeNull();
        breaker.TryAcquire("bravo").ShouldNotBeNull();
    }

    [Fact]
    public void After_the_open_duration_one_trial_goes_through_and_the_rest_wait()
    {
        var breaker = Breaker(threshold: 1);
        Fail(breaker, "alpha", 1);

        time.Advance(OpenDuration - TimeSpan.FromSeconds(1));
        breaker.TryAcquire("alpha").ShouldBeNull();
        time.Advance(TimeSpan.FromSeconds(1));

        breaker.StateOf("alpha").ShouldBe(CircuitState.HalfOpen);
        breaker.TryAcquire("alpha").ShouldNotBeNull();
        breaker.TryAcquire("alpha").ShouldBeNull();
    }

    [Fact]
    public void A_successful_trial_closes_the_circuit()
    {
        var (breaker, trial) = OpenThenTrial();

        breaker.RecordSuccess(trial);

        breaker.StateOf("alpha").ShouldBe(CircuitState.Closed);
        breaker.TryAcquire("alpha").ShouldNotBeNull();
        breaker.TryAcquire("alpha").ShouldNotBeNull();
    }

    [Fact]
    public void A_failed_trial_opens_the_circuit_for_another_whole_duration()
    {
        var (breaker, trial) = OpenThenTrial();

        breaker.RecordFailure(trial);

        breaker.StateOf("alpha").ShouldBe(CircuitState.Open);
        time.Advance(OpenDuration - TimeSpan.FromSeconds(1));
        breaker.TryAcquire("alpha").ShouldBeNull();
        time.Advance(TimeSpan.FromSeconds(1));
        breaker.TryAcquire("alpha").ShouldNotBeNull();
    }

    [Fact]
    public void A_released_trial_lets_the_next_payment_try()
    {
        var (breaker, trial) = OpenThenTrial();

        breaker.Release(trial);

        breaker.TryAcquire("alpha").ShouldNotBeNull();
    }

    [Fact]
    public void A_trial_that_never_answers_does_not_keep_the_circuit_half_open_forever()
    {
        var (breaker, _) = OpenThenTrial();
        breaker.TryAcquire("alpha").ShouldBeNull();

        time.Advance(OpenDuration);

        breaker.TryAcquire("alpha").ShouldNotBeNull();
    }

    [Fact]
    public void A_slow_success_from_before_the_circuit_opened_does_not_close_it()
    {
        var breaker = Breaker(threshold: 1);
        var slow = Acquire(breaker, "alpha");
        Fail(breaker, "alpha", 1);

        breaker.RecordSuccess(slow);

        breaker.StateOf("alpha").ShouldBe(CircuitState.Open);
        breaker.TryAcquire("alpha").ShouldBeNull();
    }

    [Fact]
    public void Only_the_trial_decides_a_half_open_circuit()
    {
        var breaker = Breaker(threshold: 1);
        var slow = Acquire(breaker, "alpha");
        Fail(breaker, "alpha", 1);
        time.Advance(OpenDuration);
        var trial = Acquire(breaker, "alpha");

        breaker.RecordFailure(slow);
        breaker.StateOf("alpha").ShouldBe(CircuitState.HalfOpen);

        breaker.RecordSuccess(trial);
        breaker.StateOf("alpha").ShouldBe(CircuitState.Closed);
    }

    [Fact]
    public void Releasing_a_lease_that_is_not_the_trial_does_not_hand_out_another_trial()
    {
        var breaker = Breaker(threshold: 1);
        var ordinary = Acquire(breaker, "alpha");
        Fail(breaker, "alpha", 1);
        time.Advance(OpenDuration);
        Acquire(breaker, "alpha");

        breaker.Release(ordinary);

        breaker.TryAcquire("alpha").ShouldBeNull();
    }

    [Fact]
    public void The_answer_of_a_trial_that_was_given_up_on_is_ignored()
    {
        var (breaker, abandoned) = OpenThenTrial();
        time.Advance(OpenDuration);
        var trial = Acquire(breaker, "alpha");

        breaker.RecordSuccess(abandoned);
        breaker.StateOf("alpha").ShouldBe(CircuitState.HalfOpen);

        breaker.RecordFailure(trial);
        breaker.StateOf("alpha").ShouldBe(CircuitState.Open);
    }

    [Fact]
    public void A_disabled_breaker_never_skips_a_processor()
    {
        var breaker = Breaker(threshold: 1, enabled: false);

        Fail(breaker, "alpha", 10);

        breaker.TryAcquire("alpha").ShouldNotBeNull();
        breaker.StateOf("alpha").ShouldBe(CircuitState.Closed);
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(101, 30)]
    [InlineData(5, 0)]
    public void Invalid_settings_are_detected(int threshold, int openSeconds) =>
        new CircuitBreakerOptions { FailureThreshold = threshold, OpenDuration = TimeSpan.FromSeconds(openSeconds) }.IsValid.ShouldBeFalse();

    private (ProcessorCircuitBreaker Breaker, CircuitLease Trial) OpenThenTrial()
    {
        var breaker = Breaker(threshold: 1);
        Fail(breaker, "alpha", 1);
        time.Advance(OpenDuration);
        return (breaker, Acquire(breaker, "alpha"));
    }

    private ProcessorCircuitBreaker Breaker(int threshold, bool enabled = true) =>
        new(Options.Create(new CircuitBreakerOptions { Enabled = enabled, FailureThreshold = threshold, OpenDuration = OpenDuration }), time);

    private static CircuitLease Acquire(ProcessorCircuitBreaker breaker, string processor) =>
        breaker.TryAcquire(processor) ?? throw new InvalidOperationException($"The circuit of {processor} is open.");

    // Each failure on a lease taken just before it, as payments do.
    private static void Fail(ProcessorCircuitBreaker breaker, string processor, int times)
    {
        for (var i = 0; i < times; i++)
        {
            breaker.RecordFailure(breaker.TryAcquire(processor) ?? throw new InvalidOperationException("The circuit is open."));
        }
    }
}
