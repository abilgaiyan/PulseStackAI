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

/// <summary>
/// A piece of model text for one agent step. Only emitted when
/// <see cref="WorkflowStreamOptions.IncludeTextDeltas"/> is set.
/// </summary>
/// <param name="StepName">The agent step producing the text.</param>
/// <param name="ParentStepName">The enclosing composite step, or null.</param>
/// <param name="Attempt">Zero-based attempt number; increases after <see cref="AttemptDiscardedProgress"/>.</param>
/// <param name="TurnIndex">Zero-based index of the model call within the attempt (tool use adds turns).</param>
/// <param name="Text">The text. Tool-call JSON is never included.</param>
public sealed record TextDeltaProgress(
    DateTimeOffset Timestamp,
    string StepName,
    string? ParentStepName,
    int Attempt,
    int TurnIndex,
    string Text) : WorkflowProgressEvent(Timestamp);

/// <summary>One model call finished. A positive <paramref name="ToolCallCount"/> marks an intermediate turn.</summary>
public sealed record ModelTurnCompletedProgress(
    DateTimeOffset Timestamp,
    string StepName,
    string? ParentStepName,
    int Attempt,
    int TurnIndex,
    int ToolCallCount) : WorkflowProgressEvent(Timestamp);

/// <summary>An attempt failed and will be retried; consumers should drop its text.</summary>
public sealed record AttemptDiscardedProgress(
    DateTimeOffset Timestamp,
    string StepName,
    string? ParentStepName,
    int Attempt,
    string Reason) : WorkflowProgressEvent(Timestamp);
