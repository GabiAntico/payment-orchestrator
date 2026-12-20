using PaymentOrchestrator.Application.Abstractions;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Application.Abstractions;

public class MicrosecondTimeProviderTests
{
    [Fact]
    public void A_time_loses_only_what_is_finer_than_a_microsecond()
    {
        var time = new DateTimeOffset(2026, 12, 20, 1, 2, 3, TimeSpan.Zero).AddTicks(1_234_567);

        MicrosecondTimeProvider.Truncate(time).ShouldBe(new DateTimeOffset(2026, 12, 20, 1, 2, 3, TimeSpan.Zero).AddTicks(1_234_560));
        MicrosecondTimeProvider.Truncate(MicrosecondTimeProvider.Truncate(time)).ShouldBe(MicrosecondTimeProvider.Truncate(time));
    }

    [Fact]
    public void The_clock_tells_whole_microseconds()
    {
        var now = MicrosecondTimeProvider.Instance.GetUtcNow();

        (now.Ticks % TimeSpan.TicksPerMicrosecond).ShouldBe(0);
        now.Offset.ShouldBe(TimeSpan.Zero);
    }
}
