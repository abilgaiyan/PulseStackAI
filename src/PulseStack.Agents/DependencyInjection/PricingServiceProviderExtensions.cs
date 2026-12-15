using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Runtime.Costing;
using PulseStack.Agents.Runtime.Costing;

namespace PulseStack.Agents.DependencyInjection;

public static class PricingServiceProviderExtensions
{
    /// <summary>Refreshes enabled provider pricing sources outside agent execution.</summary>
    /// <remarks>Failures propagate; previously published snapshots are retained on failed refresh.
    /// Providers are refreshed sequentially, not as one atomic operation.</remarks>
    public static async Task RefreshModelPricingAsync(this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        cancellationToken.ThrowIfCancellationRequested();
        var refresher = services.GetRequiredService<ModelPricingRefresher>();
        foreach (var source in services.GetServices<IModelPricingSource>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (source.IsRefreshEnabled)
                await refresher.RefreshAsync(source, cancellationToken).ConfigureAwait(false);
        }
    }
}
