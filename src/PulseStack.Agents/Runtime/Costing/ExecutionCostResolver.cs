using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Agents.Runtime.Costing;

internal sealed class ExecutionCostResolver(
    IModelPricingProvider pricingProvider,
    ICostCalculator calculator)
{
    internal AICost? Resolve(AIUsage? usage, AICost? reportedCost = null)
    {
        if (reportedCost is not null && IsValidCost(reportedCost))
            return reportedCost;

        if (usage is null ||
            usage.PromptTokens < 0 || usage.CompletionTokens < 0 ||
            usage.ReportedTotalTokens is < 0 ||
            (usage.ReportedTotalTokens is long total &&
                total < (decimal)usage.PromptTokens + usage.CompletionTokens) ||
            string.IsNullOrWhiteSpace(usage.Provider) ||
            string.IsNullOrWhiteSpace(usage.Model) ||
            string.Equals(usage.Provider, "Multiple", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(usage.Model, "Multiple", StringComparison.OrdinalIgnoreCase))
            return null;

        // A partial zero breakdown is not evidence of free execution.
        // Preserve known nonzero components as partial estimates.
        if (usage.PromptTokens == 0 && usage.CompletionTokens == 0 &&
            (usage.IsPartial || usage.ReportedTotalTokens is > 0))
            return null;

        try
        {
            if (!pricingProvider.TryGetPricing(usage.Provider, usage.Model, out var pricing) ||
                pricing is null ||
                !string.Equals(pricing.Provider, usage.Provider, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(pricing.Model, usage.Model, StringComparison.OrdinalIgnoreCase) ||
                pricing.InputPricePerMillionTokens < 0 || pricing.OutputPricePerMillionTokens < 0 ||
                string.IsNullOrWhiteSpace(pricing.Currency))
                return null;

            var cost = calculator.Calculate(usage, pricing);
            return cost is not null && IsValidCost(cost) ? cost : null;
        }
        catch (Exception)
        {
            // Optional estimates must not change the execution outcome.
            return null;
        }
    }

    private static bool IsValidCost(AICost cost) =>
        !cost.HasCurrencyConflict &&
        cost.TotalCost is >= 0m &&
        !string.IsNullOrWhiteSpace(cost.Currency) &&
        cost.PromptCost >= 0m && cost.CompletionCost >= 0m &&
        cost.ReportedTotalCost is not < 0m;
}
