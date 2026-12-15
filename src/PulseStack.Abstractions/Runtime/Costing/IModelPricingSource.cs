using PulseStack.Abstractions.Runtime.Usage;

namespace PulseStack.Abstractions.Runtime.Costing;

/// <summary>
/// Discovers model pricing for a provider independently of execution-time pricing lookup.
/// </summary>
public interface IModelPricingSource
{
    /// <summary>Gets the provider identity associated with this source.</summary>
    string Provider { get; }

    /// <summary>Whether this source participates in application-wide pricing refresh.</summary>
    bool IsRefreshEnabled => true;

    /// <summary>
    /// Retrieves available model pricing, normalized to monetary units per million tokens.
    /// Missing or unsupported rates must not be represented as zero.
    /// </summary>
    /// <remarks>
    /// Implementations may perform network requests and must honor cancellation.
    /// Discovery failures must not be represented as a successful empty snapshot.
    /// Consumers should invoke discovery outside synchronous execution-time pricing lookup.
    /// </remarks>
    Task<IReadOnlyCollection<ModelPricing>> GetPricingAsync(
        CancellationToken cancellationToken = default);
}
