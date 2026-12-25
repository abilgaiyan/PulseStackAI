namespace PulseStack.Abstractions.Workflows.Definitions;

/// <summary>
/// Declarative parallel workflow step.
/// </summary>
public sealed record ParallelStepDefinition : WorkflowStepDefinition
{
    public required string Name { get; init; }

    /// <summary>When true, branch outputs are joined as Markdown sections headed by each branch step's name.</summary>
    public bool LabelOutputs { get; init; }

    public IReadOnlyList<WorkflowStepDefinition> Steps { get; init; } = [];
}
