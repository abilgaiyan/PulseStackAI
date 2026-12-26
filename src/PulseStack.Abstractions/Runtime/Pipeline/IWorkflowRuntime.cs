using System.Runtime.CompilerServices;
using PulseStack.Abstractions.Agents;
using PulseStack.Abstractions.Workflows;

namespace PulseStack.Abstractions.Runtime.Pipeline;
public interface IWorkflowRuntime
{
    Task<WorkflowExecutionResult> ExecuteAsync(
        Workflow workflow,
        PipelineContext context,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs the workflow and reports progress as it happens: a started event, a started and
    /// completed event per step (including nested steps), and finally a completed event that
    /// carries the same result <see cref="ExecuteAsync"/> would return.
    /// </summary>
    /// <remarks>
    /// Events from concurrent Parallel branches may interleave. Stopping enumeration early
    /// cancels the run. The default implementation only reports the workflow-level events;
    /// the built-in runtime also reports every step.
    /// </remarks>
    async IAsyncEnumerable<WorkflowProgressEvent> ExecuteStreamAsync(
        Workflow workflow,
        PipelineContext context,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        yield return new WorkflowStartedProgress(DateTimeOffset.UtcNow, workflow.Name, workflow.Steps.Count);
        var result = await ExecuteAsync(workflow, context, cancellationToken).ConfigureAwait(false);
        yield return new WorkflowCompletedProgress(DateTimeOffset.UtcNow, workflow.Name, result);
    }

    /// <summary>
    /// Like <see cref="ExecuteStreamAsync(Workflow, PipelineContext, CancellationToken)"/>, with
    /// <paramref name="options"/>. The default implementation ignores the options.
    /// </summary>
    IAsyncEnumerable<WorkflowProgressEvent> ExecuteStreamAsync(
        Workflow workflow,
        PipelineContext context,
        WorkflowStreamOptions options,
        CancellationToken cancellationToken = default)
        => ExecuteStreamAsync(workflow, context, cancellationToken);
}
