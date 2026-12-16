using PulseStack.Abstractions.Assets;

namespace PulseStack.Abstractions.Runtime.Application;

/// <summary>
/// Loads and realizes one persisted Project without invoking its workflow.
/// </summary>
/// <remarks>
/// A successful result may retain dependencies bound during realization.
/// Use its realized application with the matching invocation authority within
/// the lifetime of the service provider and preparation scope.
/// </remarks>
public interface IApplicationPreparer
{
    Task<ApplicationPreparationResult> PrepareAsync(
        AssetDefinitionKey projectKey,
        CancellationToken cancellationToken = default);
}
