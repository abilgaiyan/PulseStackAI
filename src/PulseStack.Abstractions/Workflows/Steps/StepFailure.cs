namespace PulseStack.Abstractions.Workflows.Steps;

/// <summary>A safe diagnostic for an unsuccessful workflow step.</summary>
public sealed record StepFailure(
    WorkflowStepId StepId,
    string StepName,
    string Code,
    string Message);
