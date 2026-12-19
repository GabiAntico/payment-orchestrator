using System.Globalization;
using PaymentOrchestrator.Web.Api;

namespace PaymentOrchestrator.Web.Routing;

/// <summary>One rule as the form has it: text, as the person typed it, until it is checked.</summary>
public sealed class RuleInput
{
    /// <summary>Empty for any currency.</summary>
    public string? Currency { get; set; }

    /// <summary>An amount such as 500.00; empty for no minimum.</summary>
    public string? MinAmount { get; set; }

    /// <summary>An amount such as 500.00; empty for no maximum.</summary>
    public string? MaxAmount { get; set; }

    /// <summary>One processor name per slot, in order; empty slots are skipped.</summary>
    public List<string?> Processors
    {
        get => field ??= [];
        set;
    }
}

/// <summary>
/// The routing rules editor without the page: the buttons that change the list, and the checks that turn the form
/// into rules. The API checks the rules again; these checks only say, rule by rule, what to fix (D-041).
/// </summary>
public static class RoutingForm
{
    /// <summary>The API's limits (D-024).</summary>
    public const int MaxRules = 20;

    public const int MaxProcessors = 5;

    /// <summary>The form's rules for the saved ones, with one slot per processor that can be chosen.</summary>
    public static List<RuleInput> From(IReadOnlyList<RoutingRule> rules, int slots)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return [.. rules.Select(rule => new RuleInput
        {
            Currency = rule.Currency,
            MinAmount = rule.MinAmount is { } min ? Display.AmountInput(min) : null,
            MaxAmount = rule.MaxAmount is { } max ? Display.AmountInput(max) : null,
            Processors = Slots(rule.Processors, slots),
        })];
    }

    /// <summary>
    /// Applies a button of the form: <c>add</c>, or <c>up-2</c>, <c>down-2</c>, <c>remove-2</c> for the rule at index 2.
    /// Returns false for anything else, which is the save button.
    /// </summary>
    public static bool TryApply(string? action, List<RuleInput> rules, int slots)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (action == "add")
        {
            if (rules.Count < MaxRules)
            {
                rules.Add(new RuleInput { Processors = Slots([], slots) });
            }

            return true;
        }

        var dash = action?.IndexOf('-', StringComparison.Ordinal) ?? -1;
        if (dash < 0
            || !int.TryParse(action.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            || index >= rules.Count)
        {
            return false;
        }

        switch (action![..dash])
        {
            case "remove":
                rules.RemoveAt(index);
                return true;
            case "up" when index > 0:
                (rules[index - 1], rules[index]) = (rules[index], rules[index - 1]);
                return true;
            case "down" when index < rules.Count - 1:
                (rules[index + 1], rules[index]) = (rules[index], rules[index + 1]);
                return true;
            case "up" or "down":
                return true; // Already first or last: nothing moves.
            default:
                return false;
        }
    }

    /// <summary>The rules to save, or what to fix in each one: "Rule 2: …".</summary>
    public static bool TryBuild(
        IReadOnlyList<RuleInput> inputs, IReadOnlyList<Processor> processors, out List<RoutingRule> rules, out List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(processors);
        rules = [];
        errors = [];
        if (inputs.Count > MaxRules)
        {
            errors.Add($"At most {MaxRules} rules.");
            return false;
        }

        var currencies = processors.SelectMany(processor => processor.Currencies).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            var problems = new List<string>();

            var currency = string.IsNullOrWhiteSpace(input.Currency) ? null : input.Currency.Trim();
            if (currency is not null && !currencies.Contains(currency))
            {
                problems.Add($"no processor accepts {currency}");
            }

            var min = ReadAmount(input.MinAmount, "minimum", problems);
            var max = ReadAmount(input.MaxAmount, "maximum", problems);
            if ((min is not null || max is not null) && currency is null)
            {
                // 100 ARS and 100 USD are not the same amount: a range only makes sense in one currency.
                problems.Add("an amount range needs a currency");
            }

            if (min > max)
            {
                problems.Add("the minimum is more than the maximum");
            }

            var names = input.Processors.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name!.Trim()).ToList();
            if (names.Count == 0)
            {
                problems.Add("choose at least one processor");
            }
            else if (names.Count > MaxProcessors)
            {
                problems.Add($"choose at most {MaxProcessors} processors");
            }

            foreach (var twice in names.GroupBy(name => name, StringComparer.Ordinal).Where(group => group.Count() > 1))
            {
                problems.Add($"{twice.Key} is chosen twice");
            }

            foreach (var name in names.Distinct(StringComparer.Ordinal))
            {
                var processor = processors.FirstOrDefault(processor => processor.Name == name);
                if (processor is null)
                {
                    problems.Add($"there is no processor named {name}");
                }
                else if (currency is not null && !processor.Accepts(currency))
                {
                    problems.Add($"{name} does not accept {currency}");
                }
            }

            if (problems.Count > 0)
            {
                errors.Add($"Rule {i + 1}: {string.Join("; ", problems)}.");
            }
            else
            {
                rules.Add(new RoutingRule(currency, min, max, names));
            }
        }

        if (errors.Count > 0)
        {
            rules = [];
            return false;
        }

        return true;
    }

    private static long? ReadAmount(string? text, string what, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (Display.TryParseAmount(text.Trim(), out var minorUnits))
        {
            return minorUnits;
        }

        problems.Add($"the {what} must be an amount such as 500.00, more than zero, or empty");
        return null;
    }

    private static List<string?> Slots(IReadOnlyList<string> names, int slots) =>
        [.. names, .. Enumerable.Repeat<string?>(string.Empty, Math.Max(0, Math.Max(slots, 1) - names.Count))];
}
