namespace PulseStack.Abstractions.Runtime.Pipeline;

/// <summary>Options for <see cref="IWorkflowRuntime.ExecuteStreamAsync(PulseStack.Abstractions.Workflows.Workflow, PulseStack.Abstractions.Agents.PipelineContext, WorkflowStreamOptions, System.Threading.CancellationToken)"/>.</summary>
public sealed record WorkflowStreamOptions
{
    /// <summary>
    /// When true, agent steps stream model text as <see cref="TextDeltaProgress"/> events. This
    /// makes the runtime call providers in streaming mode. Off by default.
    /// </summary>
    public bool IncludeTextDeltas { get; init; }
}
