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
        breaker.TryAcquire("alpha").ShouldBeTrue();

        breaker.RecordFailure("alpha");

        breaker.StateOf("alpha").ShouldBe(CircuitState.Open);
        breaker.TryAcquire("alpha").ShouldBeFalse();
    }

    [Fact]
    public void A_success_resets_the_count_of_consecutive_failures()
    {
        var breaker = Breaker(threshold: 3);

        Fail(breaker, "alpha", 2);
        breaker.RecordSuccess("alpha");
        Fail(breaker, "alpha", 2);

        breaker.StateOf("alpha").ShouldBe(CircuitState.Closed);
    }

    [Fact]
    public void Each_processor_has_its_own_circuit()
    {
        var breaker = Breaker(threshold: 1);

        breaker.RecordFailure("alpha");

        breaker.TryAcquire("alpha").ShouldBeFalse();
        breaker.TryAcquire("bravo").ShouldBeTrue();
    }

    [Fact]
    public void After_the_open_duration_one_trial_goes_through_and_the_rest_wait()
    {
        var breaker = Breaker(threshold: 1);
        breaker.RecordFailure("alpha");

        time.Advance(OpenDuration - TimeSpan.FromSeconds(1));
        breaker.TryAcquire("alpha").ShouldBeFalse();
        time.Advance(TimeSpan.FromSeconds(1));

        breaker.StateOf("alpha").ShouldBe(CircuitState.HalfOpen);
        breaker.TryAcquire("alpha").ShouldBeTrue();
        breaker.TryAcquire("alpha").ShouldBeFalse();
    }

    [Fact]
    public void A_successful_trial_closes_the_circuit()
    {
        var breaker = OpenThenTrial();

        breaker.RecordSuccess("alpha");

        breaker.StateOf("alpha").ShouldBe(CircuitState.Closed);
        breaker.TryAcquire("alpha").ShouldBeTrue();
        breaker.TryAcquire("alpha").ShouldBeTrue();
    }

    [Fact]
    public void A_failed_trial_opens_the_circuit_for_another_whole_duration()
    {
        var breaker = OpenThenTrial();

        breaker.RecordFailure("alpha");

        breaker.StateOf("alpha").ShouldBe(CircuitState.Open);
        time.Advance(OpenDuration - TimeSpan.FromSeconds(1));
        breaker.TryAcquire("alpha").ShouldBeFalse();
        time.Advance(TimeSpan.FromSeconds(1));
        breaker.TryAcquire("alpha").ShouldBeTrue();
    }

    [Fact]
    public void A_released_trial_lets_the_next_payment_try()
    {
        var breaker = OpenThenTrial();

        breaker.Release("alpha");

        breaker.TryAcquire("alpha").ShouldBeTrue();
    }

    [Fact]
    public void A_trial_that_never_answers_does_not_keep_the_circuit_half_open_forever()
    {
        var breaker = OpenThenTrial();
        breaker.TryAcquire("alpha").ShouldBeFalse();

        time.Advance(OpenDuration);

        breaker.TryAcquire("alpha").ShouldBeTrue();
    }

    [Fact]
    public void A_disabled_breaker_never_skips_a_processor()
    {
        var breaker = Breaker(threshold: 1, enabled: false);

        Fail(breaker, "alpha", 10);

        breaker.TryAcquire("alpha").ShouldBeTrue();
        breaker.StateOf("alpha").ShouldBe(CircuitState.Closed);
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(101, 30)]
    [InlineData(5, 0)]
    public void Invalid_settings_are_detected(int threshold, int openSeconds) =>
        new CircuitBreakerOptions { FailureThreshold = threshold, OpenDuration = TimeSpan.FromSeconds(openSeconds) }.IsValid.ShouldBeFalse();

    private ProcessorCircuitBreaker OpenThenTrial()
    {
        var breaker = Breaker(threshold: 1);
        breaker.RecordFailure("alpha");
        time.Advance(OpenDuration);
        breaker.TryAcquire("alpha").ShouldBeTrue();
        return breaker;
    }

    private ProcessorCircuitBreaker Breaker(int threshold, bool enabled = true) =>
        new(Options.Create(new CircuitBreakerOptions { Enabled = enabled, FailureThreshold = threshold, OpenDuration = OpenDuration }), time);

    private static void Fail(ProcessorCircuitBreaker breaker, string processor, int times)
    {
        for (var i = 0; i < times; i++)
        {
            breaker.RecordFailure(processor);
        }
    }
}
