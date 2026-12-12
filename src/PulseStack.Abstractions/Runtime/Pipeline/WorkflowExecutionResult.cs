using PulseStack.Abstractions.Runtime.Usage;
using PulseStack.Abstractions.Workflows.Steps;

namespace PulseStack.Abstractions.Runtime.Pipeline;
public sealed class WorkflowExecutionResult 
{
    public TimeSpan? Duration { get; init; }

    public AIUsage? Usage { get; init; }

    public bool Success { get; init; }

    public string FinalOutput { get; init; } = string.Empty;

    public IReadOnlyList<StepExecutionResult> Steps { get; init; } = [];
}