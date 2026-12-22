extern alias web;

using System.Globalization;
using Shouldly;
using ChartScale = web::PaymentOrchestrator.Web.Charts.ChartScale;

namespace PaymentOrchestrator.UnitTests.Web;

// The charts' axes end and tick at round numbers, and bars are placed as CSS percentages (D-050).
public class ChartScaleTests
{
    [Theory]
    [InlineData(500, 600, new double[] { 0, 200, 400, 600 })]
    [InlineData(5000, 6000, new double[] { 0, 2000, 4000, 6000 })]
    [InlineData(250, 300, new double[] { 0, 100, 200, 300 })]
    [InlineData(1000, 1000, new double[] { 0, 500, 1000 })]
    public void The_axis_ends_at_the_first_round_number_that_holds_the_largest_value(double largest, double max, double[] ticks)
    {
        var scale = ChartScale.UpTo(largest, atLeast: 100);

        scale.Max.ShouldBe(max);
        scale.Ticks.ShouldBe(ticks);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(80)]
    public void Nothing_or_tiny_values_still_get_a_readable_axis(double largest)
    {
        var scale = ChartScale.UpTo(largest, atLeast: 100);

        scale.Max.ShouldBe(100);
        scale.Ticks.ShouldBe([0, 50, 100]);
    }

    [Theory]
    [InlineData(0.5, "50%")]
    [InlineData(1.0 / 3, "33.33%")]
    [InlineData(0, "0%")]
    [InlineData(1.5, "100%")]   // Off the axis: stops at its end.
    [InlineData(-0.2, "0%")]
    public void A_value_is_placed_as_a_css_percentage_whatever_the_culture(double value, string expected)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("es-AR");  // A decimal comma would break the CSS.
        try
        {
            ChartScale.Rates.Position(value).ShouldBe(expected);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
