using PulseStack.Abstractions.Workflows.Values;

namespace PulseStack.Abstractions.Workflows.Definitions;

/// <summary>
/// Declarative ForEach workflow step.
/// </summary>
public sealed record LoopStepDefinition : WorkflowStepDefinition
{
    public string Name { get; init; } = "ForEach";

    public required WorkflowValueDefinition Items { get; init; }

    public required WorkflowStepDefinition Step { get; init; }

    /// <summary>
    /// When true and the items value is text, the text is split into non-empty lines. Each line becomes
    /// the input of one run of the child step, and the outputs of all runs are joined one per line.
    /// </summary>
    public bool FanOutText { get; init; }
}
