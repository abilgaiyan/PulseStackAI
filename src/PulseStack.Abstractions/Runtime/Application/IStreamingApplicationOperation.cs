using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Runtime.Invocation.Application;
using PulseStack.Abstractions.Runtime.Pipeline;

namespace PulseStack.Abstractions.Runtime.Application;

/// <summary>
/// Optional streaming companion to <see cref="IApplicationOperation"/>, kept separate so the
/// frozen operation contract is unchanged. Implemented by the built-in operation.
/// </summary>
public interface IStreamingApplicationOperation
{
    /// <summary>
    /// Prepares the application and streams the workflow's progress events. Throws
    /// <see cref="ApplicationOperationException"/> when loading or realization fails.
    /// </summary>
    IAsyncEnumerable<WorkflowProgressEvent> StreamAsync(
        AssetDefinitionKey projectKey,
        ApplicationInvocationRequest request,
        WorkflowStreamOptions options,
        CancellationToken cancellationToken = default);
}
