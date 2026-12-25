using PulseStack.Abstractions.Workflows.Definitions;

namespace PulseStack.Abstractions.Workflows.Conditions;

/// <summary>
/// Declarative condition that compares a workflow value (input, current output,
/// context item or literal) with an operand. No named runtime registration is needed.
/// </summary>
public sealed record ValueConditionDefinition : ConditionDefinition
{
    public required WorkflowValueDefinition Value { get; init; }

    public required ValueConditionOperator Operator { get; init; }

    /// <summary>Right-hand side. Not used by <see cref="ValueConditionOperator.IsEmpty"/>.</summary>
    public string? Operand { get; init; }

    public bool IgnoreCase { get; init; }

    public bool Negate { get; init; }
}
