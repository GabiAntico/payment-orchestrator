namespace PaymentOrchestrator.Web.Charts;

/// <summary>One bar of a <c>BarChart</c>.</summary>
/// <param name="Value">On the chart's scale; null draws no bar and shows <paramref name="Text"/> alone.</param>
/// <param name="Text">The value as read at the bar's tip: one number, or why there is none.</param>
/// <param name="Detail">What the bar is made of, shown on hover: "5 of 6 answers".</param>
public sealed record BarRow(string Label, double? Value, string Text, string Detail);
