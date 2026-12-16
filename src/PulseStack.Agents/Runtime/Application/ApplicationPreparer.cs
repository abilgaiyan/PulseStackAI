using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Persistence.AIAssets.GraphLoading;
using PulseStack.Abstractions.Runtime.Application;
using PulseStack.Abstractions.Runtime.Realization.Application;

namespace PulseStack.Agents.Runtime.Application;

/// <summary>
/// Prepares one persisted Project through the configured loading and
/// realization authorities without invoking the realized application.
/// </summary>
internal sealed class ApplicationPreparer : IApplicationPreparer
{
    private readonly IAIAssetGraphLoader _graphLoader;
    private readonly IApplicationRealizer _realizer;

    public ApplicationPreparer(
        IAIAssetGraphLoader graphLoader,
        IApplicationRealizer realizer)
    {
        ArgumentNullException.ThrowIfNull(graphLoader);
        ArgumentNullException.ThrowIfNull(realizer);

        _graphLoader = graphLoader;
        _realizer = realizer;
    }

    public async Task<ApplicationPreparationResult> PrepareAsync(
        AssetDefinitionKey projectKey,
        CancellationToken cancellationToken = default)
    {
        var loadResult = await _graphLoader
            .LoadAsync(projectKey, cancellationToken)
            .ConfigureAwait(false);

        if (loadResult is not AIAssetGraphLoadResult.Success loadSuccess)
        {
            return new ApplicationPreparationResult.LoadOutcome(loadResult);
        }

        var realizationResult = await _realizer
            .RealizeAsync(loadSuccess.Graph, cancellationToken)
            .ConfigureAwait(false);

        if (realizationResult is not ApplicationRealizationResult.Success realizationSuccess)
        {
            return new ApplicationPreparationResult.RealizationOutcome(realizationResult);
        }

        return new ApplicationPreparationResult.Success(realizationSuccess.Application);
    }
}
