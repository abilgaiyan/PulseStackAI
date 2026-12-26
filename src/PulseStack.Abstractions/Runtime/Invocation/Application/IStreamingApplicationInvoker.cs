using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Runtime.Realization.Application;

namespace PulseStack.Abstractions.Runtime.Invocation.Application;

/// <summary>
/// Optional streaming companion to <see cref="IApplicationInvoker"/>, kept separate so the
/// frozen invoker contract is unchanged. Implemented by the built-in invoker.
/// </summary>
public interface IStreamingApplicationInvoker
{
    /// <summary>
    /// Invokes the application and streams the workflow's progress events. Holds the same
    /// single-active-invocation ownership as <see cref="IApplicationInvoker.InvokeAsync"/>
    /// until enumeration ends.
    /// </summary>
    IAsyncEnumerable<WorkflowProgressEvent> InvokeStreamAsync(
        RealizedApplication application,
        ApplicationInvocationRequest request,
        WorkflowStreamOptions options,
        CancellationToken cancellationToken = default);
}
