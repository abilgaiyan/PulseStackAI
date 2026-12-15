using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Agents.Runtime.Costing;

/// <summary>Uses valid configured pricing before automatically discovered pricing.</summary>
/// <remarks>Missing or invalid configured entries fall back to discovery. Catalog exceptions propagate.</remarks>
public sealed class ConfiguredFirstModelPricingProvider(
    ModelPricingSnapshotCache discovered,
    IModelPricingCatalog? configured = null) : IModelPricingProvider
{
    private readonly ModelPricingCatalogProvider _discovered = new(discovered);
    private readonly ModelPricingCatalogProvider? _configured =
        configured is null ? null : new(configured);

    public bool TryGetPricing(string provider, string model, out ModelPricing pricing)
    {
        if (_configured is not null && _configured.TryGetPricing(provider, model, out pricing))
            return true;

        return _discovered.TryGetPricing(provider, model, out pricing);
    }
}
