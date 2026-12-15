using System.Collections.Concurrent;
using PulseStack.Abstractions.Runtime.Costing;

namespace PulseStack.Agents.Runtime.Costing;

/// <summary>Refreshes provider pricing outside execution-time lookup.</summary>
/// <remarks>Use one shared refresher per cache. Refresh failures propagate to the caller.</remarks>
public sealed class ModelPricingRefresher(ModelPricingSnapshotCache cache)
{
    private readonly ModelPricingSnapshotCache _cache =
        cache ?? throw new ArgumentNullException(nameof(cache));
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Discovers and publishes a validated snapshot, serializing refreshes per provider.</summary>
    public async Task RefreshAsync(IModelPricingSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var provider = source.Provider;
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        cancellationToken.ThrowIfCancellationRequested();

        var gate = _gates.GetOrAdd(provider, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var prices = await source.GetPricingAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            _cache.ReplaceSnapshot(provider, prices);
        }
        finally
        {
            gate.Release();
        }
    }
}
