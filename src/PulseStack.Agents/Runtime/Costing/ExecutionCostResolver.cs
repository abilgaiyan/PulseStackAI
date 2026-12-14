using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Agents.Runtime.Costing;

internal sealed class ExecutionCostResolver(
    IModelPricingProvider pricingProvider,
    ICostCalculator calculator)
{
    internal AICost? Resolve(AIUsage? usage, AICost? reportedCost = null)
    {
        if (reportedCost is not null)
            return reportedCost;

        if (usage is null ||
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
            return pricingProvider.TryGetPricing(usage.Provider, usage.Model, out var pricing)
                ? calculator.Calculate(usage, pricing)
                : null;
        }
        catch (Exception)
        {
            // Optional estimates must not change the execution outcome.
            return null;
        }
    }
}
