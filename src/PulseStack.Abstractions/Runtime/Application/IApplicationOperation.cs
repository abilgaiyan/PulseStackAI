using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Runtime.Invocation.Application;
using PulseStack.Abstractions.Runtime.Pipeline;

namespace PulseStack.Abstractions.Runtime.Application;

/// <summary>
/// Coordinates one persisted Project application operation through loading,
/// realization, and invocation using the configured stage authorities.
/// </summary>
public interface IApplicationOperation
{
    Task<ApplicationOperationResult> ExecuteAsync(
        AssetDefinitionKey projectKey,
        ApplicationInvocationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Prepares the application and streams the workflow's progress events. Throws
    /// <see cref="ApplicationOperationException"/> when loading or realization fails.
    /// </summary>
    IAsyncEnumerable<WorkflowProgressEvent> StreamAsync(
        AssetDefinitionKey projectKey,
        ApplicationInvocationRequest request,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This application operation does not support streaming.");
}
