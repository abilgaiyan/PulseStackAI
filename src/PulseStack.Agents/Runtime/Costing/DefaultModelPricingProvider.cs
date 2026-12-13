using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Agents.Runtime.Costing;

internal sealed class DefaultModelPricingProvider : IModelPricingProvider
{
    public bool TryGetPricing(string provider, string model, out ModelPricing pricing)
    {
        // Legacy demonstration rate, not a live provider price.
        if (string.Equals(provider, "OpenRouter", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(model, "openai/gpt-4o-mini", StringComparison.OrdinalIgnoreCase))
        {
            pricing = new ModelPricing
            {
                Provider = "OpenRouter",
                Model = "openai/gpt-4o-mini",
                InputPricePerMillionTokens = 0.15m,
                OutputPricePerMillionTokens = 0.60m
            };
            return true;
        }

        pricing = null!;
        return false;
    }
}
