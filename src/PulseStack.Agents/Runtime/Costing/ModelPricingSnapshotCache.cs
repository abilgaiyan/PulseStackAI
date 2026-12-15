using System.Collections.Concurrent;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Agents.Runtime.Costing;

/// <summary>Stores independently replaceable provider pricing snapshots in memory.</summary>
public sealed class ModelPricingSnapshotCache : IModelPricingCatalog
{
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, ModelPricing>> _snapshots =
        new(StringComparer.OrdinalIgnoreCase);

    public ModelPricing? GetPricing(string provider, string model)
    {
        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(model))
            return null;

        return _snapshots.TryGetValue(provider, out var snapshot) &&
            snapshot.TryGetValue(model, out var pricing) ? pricing : null;
    }

    /// <summary>Validates and replaces a complete provider snapshot. Empty snapshots remove its rates.</summary>
    /// <remarks>Invalid snapshots leave the previous snapshot unchanged.</remarks>
    public void ReplaceSnapshot(string provider, IEnumerable<ModelPricing> prices)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentNullException.ThrowIfNull(prices);

        var snapshot = new Dictionary<string, ModelPricing>(StringComparer.OrdinalIgnoreCase);
        foreach (var price in prices)
        {
            if (price is null ||
                !string.Equals(provider, price.Provider, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(price.Model) ||
                string.IsNullOrWhiteSpace(price.Currency) ||
                price.InputPricePerMillionTokens < 0m ||
                price.OutputPricePerMillionTokens < 0m ||
                !snapshot.TryAdd(price.Model, price))
                throw new ArgumentException("Invalid or duplicate model pricing in provider snapshot.", nameof(prices));
        }

        // The dictionary is privately owned and never mutated after publication.
        _snapshots[provider] = snapshot;
    }
}
