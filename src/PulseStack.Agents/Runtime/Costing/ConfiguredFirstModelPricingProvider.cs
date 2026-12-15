using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Agents.Runtime.Costing;

/// <summary>Uses valid configured pricing before automatically discovered pricing.</summary>
/// <remarks>Missing or invalid configured entries fall back to discovery. Catalog exceptions propagate.</remarks>
public sealed class ConfiguredFirstModelPricingProvider(
    ModelPricingSnapshotCache discovered,
    IModelPricingCatalog? configured,
    IEnumerable<IModelPricingPolicy> policies) : IModelPricingProvider
{
    private readonly ModelPricingCatalogProvider _discovered = new(discovered);
    private readonly ModelPricingCatalogProvider? _configured =
        configured is null ? null : new(configured);

    private readonly IModelPricingPolicy[] _policies = policies.ToArray();

    public ConfiguredFirstModelPricingProvider(ModelPricingSnapshotCache discovered,
        IModelPricingCatalog? configured = null) : this(discovered, configured, [])
    {
    }

    public bool TryGetPricing(string provider, string model, out ModelPricing pricing)
    {
        pricing = null!;
        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(model))
            return false;

        var options = _policies.Select(policy => policy.GetOptions(provider, model))
            .OfType<ModelPricingOptions>().SingleOrDefault();
        if (options?.Mode == ModelPricingMode.Disabled)
            return false;
        if (options?.Mode == ModelPricingMode.Configured)
        {
            pricing = options.GetConfiguredPricing(provider, model)!;
            return true;
        }

        if (_configured is not null && _configured.TryGetPricing(provider, model, out pricing))
            return true;

        return _discovered.TryGetPricing(provider, model, out pricing);
    }
}
