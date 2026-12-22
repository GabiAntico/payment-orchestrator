using System.Globalization;

namespace PaymentOrchestrator.Web.Charts;

/// <summary>A chart's value axis, from zero: where it ends and its ticks, at round numbers (D-050).</summary>
public sealed class ChartScale
{
    // Steps of 1, 2, 2.5 or 5 times a power of ten: the round numbers people read axes in.
    private static readonly double[] StepFactors = [1, 2, 2.5, 5, 10];

    private ChartScale(double max, IReadOnlyList<double> ticks)
    {
        Max = max;
        Ticks = ticks;
    }

    /// <summary>Rates from 0 to 1, ticked every quarter.</summary>
    public static ChartScale Rates { get; } = new(1, [0, 0.25, 0.5, 0.75, 1]);

    public double Max { get; }

    public IReadOnlyList<double> Ticks { get; }

    /// <summary>
    /// From zero to the first round number at or above the largest value, in about three steps, so the tick labels
    /// fit a narrow chart. Never shorter than
    /// <paramref name="atLeast"/>, so a chart with nothing, or with tiny values, still has a readable axis.
    /// </summary>
    public static ChartScale UpTo(double largest, double atLeast)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(atLeast);
        var end = Math.Max(largest, atLeast);
        var rough = end / 3;
        var power = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var step = StepFactors.Select(factor => factor * power).First(candidate => candidate >= rough);
        var steps = (int)Math.Ceiling(end / step - 1e-9);
        return new ChartScale(steps * step, [.. Enumerable.Range(0, steps + 1).Select(i => Math.Round(i * step, 9))]);
    }

    /// <summary>Where a value sits along the axis, as a CSS percentage ("62.5%"); values off the axis stop at its ends.</summary>
    public string Position(double value) =>
        (Math.Clamp(value / Max, 0, 1) * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
}
