using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Agents.Runtime.Costing;

internal sealed class UnconfiguredModelPricingProvider : IModelPricingProvider
{
    public bool TryGetPricing(string provider, string model, out ModelPricing pricing)
    {
        pricing = null!;
        return false;
    }
}
