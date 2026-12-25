using PulseStack.Abstractions.Workflows.Steps;

namespace PulseStack.Abstractions.Runtime.Pipeline;

/// <summary>
/// One progress notification from <see cref="IWorkflowRuntime.ExecuteStreamAsync"/>.
/// </summary>
public abstract record WorkflowProgressEvent(DateTimeOffset Timestamp);

/// <summary>The workflow began executing.</summary>
public sealed record WorkflowStartedProgress(
    DateTimeOffset Timestamp,
    string WorkflowName,
    int StepCount) : WorkflowProgressEvent(Timestamp);

/// <summary>A step began executing. Steps nested in composite steps report their parent.</summary>
/// <param name="StepName">The step's name.</param>
/// <param name="StepKind">The runtime step type, for example RunStep or ParallelStep.</param>
/// <param name="ParentStepName">The enclosing composite step, or null for a top-level step.</param>
public sealed record StepStartedProgress(
    DateTimeOffset Timestamp,
    string StepName,
    string StepKind,
    string? ParentStepName) : WorkflowProgressEvent(Timestamp);

/// <summary>A step finished, successfully or not.</summary>
public sealed record StepCompletedProgress(
    DateTimeOffset Timestamp,
    string StepName,
    string StepKind,
    string? ParentStepName,
    StepExecutionResult Result) : WorkflowProgressEvent(Timestamp);

/// <summary>The workflow finished. Always the last event of a stream that was not cancelled or faulted.</summary>
public sealed record WorkflowCompletedProgress(
    DateTimeOffset Timestamp,
    string WorkflowName,
    WorkflowExecutionResult Result) : WorkflowProgressEvent(Timestamp);
