using PulseStack.Abstractions.Runtime.Pipeline;
using PulseStack.Abstractions.Runtime.Realization.Application;

namespace PulseStack.Abstractions.Runtime.Invocation.Application;

public interface IApplicationInvoker
{
    Task<ApplicationInvocationResult> InvokeAsync(
        RealizedApplication application,
        ApplicationInvocationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Invokes the application and streams the workflow's progress events. Holds the same
    /// single-active-invocation ownership as <see cref="InvokeAsync"/> until enumeration ends.
    /// </summary>
    IAsyncEnumerable<WorkflowProgressEvent> InvokeStreamAsync(
        RealizedApplication application,
        ApplicationInvocationRequest request,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This application invoker does not support streaming.");
}
