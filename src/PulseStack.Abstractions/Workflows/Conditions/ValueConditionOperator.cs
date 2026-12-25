namespace PulseStack.Abstractions.Workflows.Conditions;

/// <summary>
/// Closed set of operators for <see cref="ValueConditionDefinition"/>.
/// </summary>
public enum ValueConditionOperator
{
    Equals,
    Contains,
    StartsWith,
    IsEmpty
}
