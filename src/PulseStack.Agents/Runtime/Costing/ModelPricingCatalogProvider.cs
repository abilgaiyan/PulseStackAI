using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Agents.Runtime.Costing;

/// <summary>Resolves configured pricing using both provider and model identity.</summary>
public sealed class ModelPricingCatalogProvider(IModelPricingCatalog catalog)
    : IModelPricingProvider
{
    private readonly IModelPricingCatalog _catalog =
        catalog ?? throw new ArgumentNullException(nameof(catalog));

    public bool TryGetPricing(string provider, string model, out ModelPricing pricing)
    {
        pricing = null!;
        if (string.IsNullOrWhiteSpace(provider) ||
            string.IsNullOrWhiteSpace(model))
            return false;

        var candidate = _catalog.GetPricing(provider, model);
        if (candidate is null ||
            !string.Equals(candidate.Provider, provider, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(candidate.Model, model, StringComparison.OrdinalIgnoreCase) ||
            candidate.InputPricePerMillionTokens < 0 ||
            candidate.OutputPricePerMillionTokens < 0 ||
            string.IsNullOrWhiteSpace(candidate.Currency))
            return false;

        pricing = candidate;
        return true;
    }
}
