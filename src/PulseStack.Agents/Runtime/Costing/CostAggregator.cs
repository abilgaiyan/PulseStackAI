using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Agents.Runtime.Costing;

internal static class CostAggregator
{
    internal static AICost? Aggregate(IEnumerable<AICost?> costs)
    {
        ArgumentNullException.ThrowIfNull(costs);

        var snapshot = costs.ToList();
        var known = snapshot.OfType<AICost>().ToList();
        if (known.Count == 0)
            return null;

        var currency = known[0].Currency;
        if (known.Any(cost => cost.HasCurrencyConflict) ||
            string.IsNullOrWhiteSpace(currency) ||
            known.Any(cost => !string.Equals(
                currency, cost.Currency, StringComparison.OrdinalIgnoreCase)))
            return new AICost
            {
                HasCurrencyConflict = true,
                Currency = string.Empty,
                IsPartial = true,
                Source = known.All(cost => cost.Source == known[0].Source)
                    ? known[0].Source
                    : AICostSource.Mixed
            };

        if (known.Any(cost => cost.TotalCost is null))
            return OverflowResult();

        if (snapshot.Count == 1)
            return known[0];

        try
        {
            var aggregate = new AICost
            {
                PromptCost = known.Sum(cost => cost.PromptCost),
                CompletionCost = known.Sum(cost => cost.CompletionCost),
                ReportedTotalCost = known.Any(cost => cost.ReportedTotalCost.HasValue)
                    ? known.Sum(cost => cost.TotalCost)
                    : null,
                Source = known.All(cost => cost.Source == known[0].Source)
                    ? known[0].Source
                    : AICostSource.Mixed,
                Currency = currency,
                IsPartial = snapshot.Any(cost => cost is null || cost.IsPartial)
            };
            return aggregate.TotalCost is null ? OverflowResult() : aggregate;
        }
        catch (OverflowException)
        {
            return OverflowResult();
        }

        AICost OverflowResult() => new()
        {
            HasArithmeticOverflow = true,
            IsPartial = true,
            Currency = currency,
            Source = known.All(cost => cost.Source == known[0].Source)
                ? known[0].Source
                : AICostSource.Mixed
        };
    }
}
